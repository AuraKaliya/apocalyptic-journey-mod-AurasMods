using AuraToolsExp.Dll.Features.CustomCards;
using AuraToolsExp.Dll.Features.PixelEmoji;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static partial class AuraToolsTestSuite
{
    private static void TestCustomCardImages()
    {
        var raster=new CardImageRaster(4,2,Enumerable.Repeat(0xFFFFFFFFu,8).ToArray());
        byte[] ConvertImage(CardImagePlacement placement,int size=64)=>Convert.FromBase64String(CardBlueprintImage.Convert(raster,size,placement).Pixels);
        var fit=ConvertImage(new());
        Assert(fit.Take(16*64).All(p=>p==0)&&fit.Skip(16*64).Take(32*64).All(p=>p==2)&&fit.Skip(48*64).All(p=>p==0),"wide artwork fits centrally with transparent top/bottom padding");
        var cover=ConvertImage(new(){Fit=CardImageFit.Cover});
        Assert(cover.All(p=>p==2),"cover fills square without transparent gaps");
        var stretch=ConvertImage(new(){Fit=CardImageFit.Stretch});
        Assert(stretch.All(p=>p==2),"stretch fills square with full original bounds");
        raster=new(2,4,Enumerable.Repeat(0xFFFFFFFFu,8).ToArray());fit=ConvertImage(new());
        Assert(Enumerable.Range(0,64).All(y=>fit[y*64]==0&&fit[y*64+16]==2&&fit[y*64+47]==2&&fit[y*64+63]==0),"portrait art preserves proportions with side padding");
        raster=new(4,2,new[]{0xFFFFFFFFu,0xFFFFFFFFu,0xB82E35FFu,0xB82E35FFu,0xFFFFFFFFu,0xFFFFFFFFu,0xB82E35FFu,0xB82E35FFu});
        var left=ConvertImage(new(){Fit=CardImageFit.Cover,OffsetX=.5,Zoom=2});var right=ConvertImage(new(){Fit=CardImageFit.Cover,OffsetX=-.5,Zoom=2});
        Assert(left.Count(p=>p==2)>right.Count(p=>p==2),"dragged cropping chooses a different part of the source");
        var placement=new CardImagePlacement{Fit=CardImageFit.Cover,Zoom=999,OffsetX=999,OffsetY=-999};var bounds=placement.Bounds(4,2);
        Assert(bounds.X<=0&&bounds.Y<=0&&bounds.X+bounds.Width>=1&&bounds.Y+bounds.Height>=1,"cover clamps zoom/offset to keep the square filled");
        raster=new(1,1,new[]{0xFFFFFF4Cu});Assert(ConvertImage(new()).All(p=>p==0),"alpha threshold retains transparent pixels");
        raster=new(1,1,new[]{0xFFFFFF4Du});Assert(ConvertImage(new()).All(p=>p==2),"alpha above threshold maps to the opaque palette");
        raster=new(2,1,new[]{0x00000000u,0xFFFFFFFFu});
        uint blended=raster.Sample(.5,.5);Assert((blended>>24)==255&&(blended&255)==128,"transparent source RGB does not darken resampled edges");
        Assert(ConvertImage(new(),128).Length==128*128,"128px output uses the requested canvas resolution");

        var legacy=new CustomCardDocument{SchemaVersion=4};legacy.Artwork=new(){Size=32,UsePixels=true,Pixels=Convert.ToBase64String(Enumerable.Range(0,1024).Select(i=>(byte)(i%32)).ToArray()),TemplateIcon="old-source"};
        var old=JsonConvert.SerializeObject(legacy);var upgraded=CardBlueprintMigration.Read(old);
        var before=Convert.FromBase64String(legacy.Artwork.Pixels);var after=Convert.FromBase64String(upgraded.Artwork.Pixels);
        Assert(upgraded.SchemaVersion==5&&upgraded.Artwork.Size==64&&upgraded.Artwork.TemplateIcon==""&&upgraded.Artwork.UsePixels,"v4 pixel art migrates to the canonical canvas format");
        Assert(Enumerable.Range(0,4096).All(i=>after[i]==before[(i/64/2)*32+(i%64/2)]),"32px migration repeats each pixel into an exact 2x2 block");
        Assert(CardPixelCanvas.Png(legacy.Artwork).Length>0,"independently crafted legacy 32px artwork remains readable");
        legacy.Artwork=new(){UsePixels=false,TemplateIcon="missing-source"};upgraded=CardBlueprintMigration.Read(JsonConvert.SerializeObject(legacy));
        Assert(!upgraded.Artwork.UsePixels&&upgraded.Artwork.TemplateIcon=="missing-source"&&!CustomCardCompiler.Compile(upgraded).Success,"legacy external image is retained as editable pending conversion and cannot bypass canvas crafting");
        CardBlueprintStoragePolicy.Serialize(upgraded);
        var shortLegacy=JObject.Parse(old);((JObject)shortLegacy["Artwork"]!).Remove("UsePixels");((JObject)shortLegacy["Artwork"]!).Remove("TemplateIcon");
        upgraded=CardBlueprintMigration.Read(shortLegacy.ToString());
        Assert(!upgraded.Artwork.UsePixels&&upgraded.Artwork.TemplateIcon==CustomCardArtwork.NativeFallbackIcon,"legacy omitted properties retain their original external-art defaults");
        var fresh=new CustomCardDocument();Assert(fresh.Artwork.UsePixels&&fresh.Artwork.TemplateIcon==""&&CustomCardCompiler.Compile(fresh).Success,"new works start with a valid independent canvas");
    }
}
