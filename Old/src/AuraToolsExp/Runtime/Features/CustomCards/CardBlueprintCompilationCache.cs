using System;

namespace AuraToolsExp.Dll.Features.CustomCards;

/// <summary>Owned by one editing session. Content and resource changes invalidate; layout and browsing do not.</summary>
internal sealed class CardBlueprintCompilationCache
{
    private CustomCardDocument? owner;
    private CustomCardCompilation? result;
    private string locale = "";
    internal int CompilationCount { get; private set; }
    internal void Invalidate()=>result=null;
    internal CustomCardCompilation Get(CustomCardDocument document,Func<string,string?>? stateName=null)
    {
        if(owner!=document||result==null||locale!=Infrastructure.AuraToolsText.CurrentLocale)
        {
            locale=Infrastructure.AuraToolsText.CurrentLocale;
            owner=document;result=CustomCardCompiler.Compile(document,stateName);CompilationCount++;
        }
        return result;
    }
}
