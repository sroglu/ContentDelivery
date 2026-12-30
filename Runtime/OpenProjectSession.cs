using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery
{
    /// <summary>
    /// The session of an editor with the fast path on: its source serves the open project and is registered already
    /// (<see cref="AssetSourcePlace.Project"/>). So there is nothing to update, to register or to give up.
    /// </summary>
    internal sealed class OpenProjectSession : ContentSession
    {
        public override bool HasContent => true;

        public override bool IsFromServer => false;

        public override string CatalogFileName => string.Empty;

        public override Task<UpdateOutcome> Loading { get; } =
            Task.FromResult(new UpdateOutcome(UpdateResult.NotAsked, "The open project is the content.", 0));

        public override UniTask<UpdateOutcome> UpdateAsync(IProgress<float> progress, CancellationToken cancellationToken) => Loading.AsUniTask();

        public override bool Use()
        {
            ContentDeliveryBootstrap.ConnectWithEngine(); // late-bound atlases come from the project too
            return true;
        }

        public override bool HasPack(string pack) => true;

        public override bool KnowsPack(string pack) => true;

        public override long SizeOfPack(string pack) => 0;

        public override IReadOnlyList<string> PacksToLoad => Array.Empty<string>();

        public override UniTask<UpdateOutcome> LoadPackAsync(string pack, IProgress<float> progress) =>
            UniTask.FromResult(new UpdateOutcome(UpdateResult.NothingNew, "The open project has the pack '" + pack + "'.", 0));

        public override void Works() { }

        public override UniTask<bool> UseContentOfTheAppAsync() => UniTask.FromResult(false);

        protected override UniTask EndAsync() => UniTask.CompletedTask;
    }
}
