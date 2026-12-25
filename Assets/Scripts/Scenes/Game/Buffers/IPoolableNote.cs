using MajdataPlay.Scenes.Game.Notes;
using System;
#nullable enable

namespace MajdataPlay.Scenes.Game.Buffers
{
    internal interface IPoolableNote<TInfo, TMember> : IStatefulNote, INoteQueueMember<TMember>
#if !GODOT
        , IGameObjectProvider
#endif
        where TInfo : NotePoolingInfo where TMember : NoteQueueInfo
    {
        public void Init(TInfo poolingInfo);
    }
}
