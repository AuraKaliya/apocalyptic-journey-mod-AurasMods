using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Presentation;

public enum PictureUse { Illustration,Frame,Paper,Portrait }
public sealed class PersonalPicture
{
    public string Id {get;}
    public string Title {get;}
    public string Subject {get;}
    public PictureUse Use {get;}
    public string Revision {get;}
    public bool Available {get;}
    public int Actions {get;}
    internal PersonalPicture(string id,string title,string subject,PictureUse use,string revision,bool available,int actions)
    {Id=id;Title=title;Subject=subject;Use=use;Revision=revision;Available=available;Actions=actions;}
}
public interface IPictureImport:IDisposable
{
    ViewBitmap Preview {get;}
    int Actions {get;}
    Result<ViewBitmap> Crop(float zoom,float x,float y);
    Result<PersonalPicture> Save(string title,PersonalPicture? replace=null);
}
public interface IPersonalPictures
{
    Result<IReadOnlyList<PersonalPicture>> Pictures();
    Result<IDisposable> ChoosePicture(PictureUse use,string subject,Action<Result<IPictureImport>> done);
    Result<Unit> RemovePicture(PersonalPicture shown);
}
