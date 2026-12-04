using System;
using System.Linq;

namespace Aura.Core.Api.Content
{
    /// <summary>Addresses a sprite or audio clip from the game's own resources.</summary>
    public static class GameMedia
    {
        public static string Sprite(string resourcePath)=>Address("game:sprite/",resourcePath);
        public static string Audio(string resourcePath)=>Address("game:audio/",resourcePath);

        private static string Address(string prefix,string path)
        {
            if(string.IsNullOrWhiteSpace(path) || path.Contains("\\") || path.Contains(":") ||
                path.StartsWith("Mods/",StringComparison.OrdinalIgnoreCase) ||
                path.Split('/').Any(p=>p.Length==0 || p=="." || p==".." || p!=p.Trim()))
                throw new ArgumentException("Expected a relative game resource name.",nameof(path));
            return prefix+path;
        }
        public static bool TryResolveAddress(string value,out ResourceKind kind,out string path)
        {
            const string sprite="game:sprite/",audio="game:audio/";
            kind=ResourceKind.Other;path="";
            if(string.IsNullOrEmpty(value))return false;
            if(value.StartsWith(sprite,StringComparison.Ordinal)){kind=ResourceKind.Image;path=value.Substring(sprite.Length);}
            else if(value.StartsWith(audio,StringComparison.Ordinal)){kind=ResourceKind.Audio;path=value.Substring(audio.Length);}
            else return false;
            try{return (kind==ResourceKind.Image?Sprite(path):Audio(path))==value;}
            catch(ArgumentException){return false;}
        }
    }
}
