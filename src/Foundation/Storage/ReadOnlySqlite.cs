using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Aura.Foundation.Storage;

/// <summary>A Windows SQLite read transaction. Files and auxiliary journals belong to the installed game's original store.</summary>
public sealed class ReadOnlySqlite:IDisposable
{
    private FileStream? cleanFile;
    private IntPtr handle;
    public ReadOnlySqlite(string file)
    {
        file=Path.GetFullPath(file);
        var directory=Path.GetDirectoryName(file)??throw new ArgumentException("缺少数据库目录。");
        string filename=Path.GetFileName(file);
        file=AtomicFileStore.Resolve(directory,filename);
        string wal=AtomicFileStore.Resolve(directory,filename+"-wal"),shm=AtomicFileStore.Resolve(directory,filename+"-shm");
        if(!File.Exists(file))throw new FileNotFoundException("原数据库不存在。",file);
        try
        {
            bool running=File.Exists(wal)&&new FileInfo(wal).Length>0;
            if(running&&!File.Exists(shm))throw new IOException("原数据库的日志仍待结转，请在原写入完成后重试。");
            if(!running)cleanFile=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(!running&&File.Exists(wal)&&new FileInfo(wal).Length>0)throw new IOException("原数据库刚开始写入，请重新读取。");
            string uri=new Uri(file).AbsoluteUri+"?mode=ro"+(running?"":"&immutable=1");
            Check(Native.sqlite3_open_v2(Encoding.UTF8.GetBytes(uri+"\0"),out handle,1|64,IntPtr.Zero));
            using var begin=Prepare("BEGIN",Array.Empty<object?>());begin.Next();
        }
        catch{Dispose();throw;}
    }
    private void Check(int code)
    {
        if(code!=0)throw new InvalidDataException("SQLite 只读查询失败 "+(handle==IntPtr.Zero?code.ToString():
            Marshal.PtrToStringUni(Native.sqlite3_errmsg16(handle))??code.ToString()));
    }
    /// <summary>Executes one parameterized SELECT or WITH query. Values may be text, signed integer, double or null.</summary>
    public Statement Query(string sql,params object?[] values)
    {
        if(string.IsNullOrWhiteSpace(sql))throw new ArgumentException("缺少查询。");
        string start=sql.TrimStart();
        if(!start.StartsWith("SELECT",StringComparison.OrdinalIgnoreCase)&&!start.StartsWith("WITH",StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("这个连接仅读取查询结果。");
        return Prepare(sql,values);
    }
    private Statement Prepare(string sql,object?[] values)
    {
        if(handle==IntPtr.Zero)throw new ObjectDisposedException(nameof(ReadOnlySqlite));
        if(sql.Contains("\0"))throw new ArgumentException("查询中含无效字符。");
        IntPtr encoded=Marshal.StringToHGlobalUni(sql),statement=IntPtr.Zero;
        try
        {
            Check(Native.sqlite3_prepare16_v2(handle,encoded,-1,out statement,out var tail));
            if(statement==IntPtr.Zero||Native.sqlite3_stmt_readonly(statement)!=1||!string.IsNullOrWhiteSpace(Marshal.PtrToStringUni(tail)))
                throw new InvalidDataException("需要一条只读 SQLite 查询。");
            if(Native.sqlite3_bind_parameter_count(statement)!=values.Length)throw new ArgumentException("查询占位符与实参数量不同。");
            for(int i=0;i<values.Length;i++)
            {
                int slot=i+1;
                Check(values[i] switch{
                    null=>Native.sqlite3_bind_null(statement,slot),
                    string s=>Native.sqlite3_bind_text16(statement,slot,s,checked(s.Length*2),new IntPtr(-1)),
                    int n=>Native.sqlite3_bind_int64(statement,slot,n),
                    long n=>Native.sqlite3_bind_int64(statement,slot,n),
                    double n=>Native.sqlite3_bind_double(statement,slot,n),
                    _=>throw new ArgumentException("不支持此查询参数类型。")});
            }
            return new Statement(this,statement);
        }
        catch{if(statement!=IntPtr.Zero)Native.sqlite3_finalize(statement);throw;}
        finally{Marshal.FreeHGlobal(encoded);}
    }
    public sealed class Statement:IDisposable
    {
        private readonly ReadOnlySqlite db;private IntPtr stmt;
        internal Statement(ReadOnlySqlite db,IntPtr stmt){this.db=db;this.stmt=stmt;}
        private IntPtr Handle=>stmt!=IntPtr.Zero&&db.handle!=IntPtr.Zero?stmt:throw new ObjectDisposedException(nameof(Statement));
        public bool Next(){int code=Native.sqlite3_step(Handle);if(code==100)return true;if(code!=101)db.Check(code);return false;}
        public long Integer(int column)=>Native.sqlite3_column_int64(Handle,column);
        public string Text(int column,int maxCharacters=16*1024*1024)
        {
            var data=Native.sqlite3_column_text16(Handle,column);int count=Native.sqlite3_column_bytes16(Handle,column)/2;
            if(count>maxCharacters)throw new InvalidDataException("原数据文字超过支持范围。");
            return data==IntPtr.Zero?"":Marshal.PtrToStringUni(data,count)??"";
        }
        public byte[] Blob(int column,int maxBytes=512*1024*1024)
        {
            int size=Native.sqlite3_column_bytes(Handle,column);
            if(size<0||size>maxBytes)throw new InvalidDataException("原数据块长度超过支持范围。");
            if(size==0)return Array.Empty<byte>();var bytes=new byte[size];
            Marshal.Copy(Native.sqlite3_column_blob(Handle,column),bytes,0,size);return bytes;
        }
        public void Dispose(){if(stmt!=IntPtr.Zero){Native.sqlite3_finalize(stmt);stmt=IntPtr.Zero;}}
    }
    public void Dispose(){if(handle!=IntPtr.Zero){Native.sqlite3_close_v2(handle);handle=IntPtr.Zero;}cleanFile?.Dispose();cleanFile=null;}
    private static class Native
    {
        private const string Library="winsqlite3";
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]internal static extern int sqlite3_open_v2(byte[] filename,out IntPtr db,int flags,IntPtr vfs);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]internal static extern int sqlite3_close_v2(IntPtr db);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]internal static extern int sqlite3_prepare16_v2(IntPtr db,IntPtr sql,int size,out IntPtr stmt,out IntPtr tail);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]internal static extern int sqlite3_stmt_readonly(IntPtr stmt);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]internal static extern int sqlite3_bind_parameter_count(IntPtr stmt);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]internal static extern int sqlite3_bind_text16(IntPtr stmt,int index,[MarshalAs(UnmanagedType.LPWStr)]string text,int size,IntPtr destructor);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]internal static extern int sqlite3_bind_int64(IntPtr stmt,int index,long value);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]internal static extern int sqlite3_bind_double(IntPtr stmt,int index,double value);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]internal static extern int sqlite3_bind_null(IntPtr stmt,int index);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]internal static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]internal static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]internal static extern IntPtr sqlite3_errmsg16(IntPtr db);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]internal static extern long sqlite3_column_int64(IntPtr stmt,int column);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]internal static extern int sqlite3_column_bytes(IntPtr stmt,int column);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]internal static extern int sqlite3_column_bytes16(IntPtr stmt,int column);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]internal static extern IntPtr sqlite3_column_blob(IntPtr stmt,int column);
        [DllImport(Library,CallingConvention=CallingConvention.Cdecl)]internal static extern IntPtr sqlite3_column_text16(IntPtr stmt,int column);
    }
}
