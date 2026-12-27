using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Aura.Foundation.Storage;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Combat.Tactics;

/// <summary>One private child process, no inbound socket or secrets on the command line.</summary>
internal sealed class AgentChannel:IDisposable
{
    internal sealed class Answer
    {
        public string Text {get;set;}="";
        public string Error {get;set;}="";
        public long? Used {get;set;}
        public int Calls {get;set;}
        public int Requests {get;set;}
    }
    // Each Run owns a separate sequence. A late receipt settles only that run's own debit.
    internal sealed class UsageLedger
    {
        private readonly object gate=new();
        private int sent,reported;
        private long used;
        internal int Revision {get {lock(gate)return sent+reported;}}
        internal (int Sent,int Unknown,long Used) Read()
        {lock(gate)return (sent,sent-reported,used);}

        internal sealed class Request
        {
            private readonly UsageLedger ledger;
            private int last,settled;
            internal Request(UsageLedger ledger){this.ledger=ledger;}
            internal void Sent(int index)
            {
                if(index!=last+1)throw new InvalidDataException();
                last=index;
                lock(ledger.gate)ledger.sent++;
            }
            internal void Report(int index,long tokens)
            {
                if(index!=last||index<=settled||tokens<=0||tokens>int.MaxValue)throw new InvalidDataException();
                settled=index;
                lock(ledger.gate){ledger.used+=tokens;ledger.reported++;}
            }
        }
    }
    private readonly PublishedFile file;
    private readonly object gate=new();
    private readonly string variable;
    private Process? process;
    private bool disposed;
    private readonly SemaphoreSlim outbound=new(1,1);
    private string? active;
    // Unity Mono can tear down a pipe's async continuation while a cancelled process is exiting.
    // One background reader owns the entire exchange. Close can interrupt it without blocking Unity.
    private void Send(Process child,object frame,CancellationToken token,string? request=null)
    {
        byte[] data=Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(frame)+"\n");
        outbound.Wait(token);
        try
        {
            // Ordinary frames may have queued before a cancellation. Only the closing frame bypasses this check.
            if(request!=null)
            {
                lock(gate)
                    if(disposed||process!=child||active!=request)throw new OperationCanceledException();
            }
            var input=child.StandardInput.BaseStream;
            token.ThrowIfCancellationRequested();
            input.Write(data,0,data.Length);
            input.Flush();
        }
        finally{outbound.Release();}
    }
    internal AgentChannel(PublishedFile file,string keyVariable)
    {
        this.file=file;variable=keyVariable;
    }
    internal Task<Answer> Run(string request,int seconds,Func<string,JObject,string>? query=null,Action<string>? delta=null,Func<bool>? finalOnly=null,UsageLedger? usage=null)
    {
        return Task.Factory.StartNew(()=>
        {
            string id=Guid.NewGuid().ToString("N");
            var meter=usage==null?null:new UsageLedger.Request(usage);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            using var cancel=timeout.Token.Register(Dispose);
            try
            {
                if(request.Length>8388608)throw new InvalidDataException();
                Process? child;
                lock(gate)
                {
                    if(disposed)throw new OperationCanceledException();
                    active=id;child=process;
                }
                if(child==null||child.HasExited)
                {
                    string executable=file.FullPath;
                    using var pinned=File.OpenRead(executable);
                    file.Verify(pinned);
                    lock(gate)
                    {
                        if(disposed)throw new OperationCanceledException();
                        process?.Dispose();
                        var info=new ProcessStartInfo(executable){CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                            WorkingDirectory=Path.GetDirectoryName(executable),UseShellExecute=false,RedirectStandardInput=true,
                            RedirectStandardOutput=true,StandardOutputEncoding=new UTF8Encoding(false)};
                        // No provider SDK may infer credentials, project, proxy or logging settings from the game.
                        info.EnvironmentVariables.Clear();
                        foreach(string name in new[]{"SystemRoot","WINDIR","TEMP","TMP"})
                            if(Environment.GetEnvironmentVariable(name) is {} required)info.EnvironmentVariables[name]=required;
                        if(variable.Length!=0&&Environment.GetEnvironmentVariable(variable) is {} secret)
                        {
                            info.EnvironmentVariables["AURA_MODEL_KEY_NAME"]=variable;
                            info.EnvironmentVariables["AURA_MODEL_SECRET"]=secret;
                        }
                        child=process=Process.Start(info)??throw new InvalidOperationException();
                    }
                }
                var envelope=JObject.Parse(request);
                envelope["Request"]=id;
                Send(child,envelope,timeout.Token,id);
                int serial=0,received=0;
                while(true)
                {
                    var line=child.StandardOutput.ReadLine();
                    if(line==null||line.Length>8388608)throw new InvalidDataException();
                    var response=JObject.Parse(line);
                    if((string?)response["Request"]!=id)throw new InvalidDataException();
                    if(response["Outgoing"] is JValue {Type:JTokenType.Integer} sent)
                    {
                        if(meter==null)throw new InvalidDataException();
                        meter.Sent(checked((int)sent));continue;
                    }
                    if(response["Receipt"] is JValue {Type:JTokenType.Integer} receipt)
                    {
                        if(meter==null||response["Tokens"]?.Type!=JTokenType.Integer)throw new InvalidDataException();
                        meter.Report(checked((int)receipt),(long)response["Tokens"]!);continue;
                    }
                    if(response["Delta"] is JValue {Value:string part})
                    {
                        if(part.Length==0||(received+=part.Length)>17760)throw new InvalidDataException();
                        delta?.Invoke(part);continue;
                    }
                    if(response["Ask"]==null)return response.ToObject<Answer>()??throw new InvalidDataException();
                    if(query==null||++serial>128||line.Length>8192||response["Call"]?.Type!=JTokenType.Integer||
                        (int)response["Call"]! !=serial||response["Args"] is not JObject args)throw new InvalidDataException();
                    timeout.Token.ThrowIfCancellationRequested();
                    var result=query((string?)response["Ask"]??"",args);
                    timeout.Token.ThrowIfCancellationRequested();
                    lock(gate){if(disposed||process!=child)throw new OperationCanceledException();}
                    Send(child,new{Request=id,Call=serial,Result=result,FinalOnly=finalOnly?.Invoke()==true},timeout.Token,id);
                }
            }
            catch(Exception)
            {
                Dispose();
                return new Answer{Error=timeout.IsCancellationRequested?"模型超时，使用本地策略。":"无法连接本机战术 Agent。"};
            }
            finally{lock(gate){if(active==id)active=null;}}
        },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
    }
    public void Dispose()=>Close(false);
    internal void Close(bool stateChanged)
    {
        Process? old;string? id;
        lock(gate){disposed=true;old=process;process=null;id=active;}
        if(old==null)return;
        _=Task.Run(()=>
        {
            void Kill()
            {
                try{if(!old.HasExited)old.Kill();}
                catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception){}
            }
            using var deadline=new CancellationTokenSource(350);
            var watchdog=deadline.Token.Register(Kill);
            try
            {
                if(id!=null&&!old.HasExited)
                {
                    Send(old,new{Request=id,Cancel=!stateChanged,StateChanged=stateChanged},deadline.Token);
                }
            }
            catch(Exception e) when(e is IOException or OperationCanceledException or InvalidOperationException or System.ComponentModel.Win32Exception){}
            finally
            {
                try{old.StandardInput.Close();}
                catch(Exception e) when(e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception){}
                try{if(!old.HasExited&&!old.WaitForExit(180))old.Kill();}
                catch(Exception e) when(e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception){}
                watchdog.Dispose();
                old.Dispose();
            }
        });
    }
}
