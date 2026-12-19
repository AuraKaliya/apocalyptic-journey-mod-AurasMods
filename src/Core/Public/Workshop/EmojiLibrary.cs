using System;
using System.Collections.Generic;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Workshop;

public interface IEmojiLibrary
{
    Result<Unit> ArrangeFavorites(IReadOnlyList<PublishedResourceRef> before,int index,int destination,PublishedResourceRef? replacement=null);
    Result<IDisposable> ChooseEmoji(Action<Result<PixelArt>> preview);
}
