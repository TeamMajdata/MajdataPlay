using System;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>The commands that a login input frame can request from the authorization state machine.</summary>
    [Flags]
    internal enum UiLoginCommandFlags
    {
        /// <summary>No command.</summary>
        None = 0,
        /// <summary>Requests a new QR code authorization session.</summary>
        RefreshQrCode = 1,
        /// <summary>Cancels the current authorization attempt and leaves the login scene.</summary>
        Cancel = 2,
        /// <summary>Submits the current credentials.</summary>
        Submit = 4
    }

    /// <summary>
    /// A single-slot mailbox for login commands. Commands are tagged with the published frame and authorization stage
    /// generation; same-frame commands merge, stale commands expire, and consumption clears the slot.
    /// </summary>
    internal struct UiCommandMailbox
    {
        /// <summary>The frame number of the pending command.</summary>
        private ulong _frame;

        /// <summary>The input generation of the pending command.</summary>
        private uint _inputGeneration;

        /// <summary>The authorization stage that accepted the pending command.</summary>
        private uint _stageGeneration;

        /// <summary>The merged flags of the pending command.</summary>
        private UiLoginCommandFlags _flags;

        /// <summary>Whether the slot holds a command.</summary>
        private bool _hasCommand;

        /// <summary>Adds or merges a command for the current frame and stage.</summary>
        /// <param name="frame">The published input frame.</param>
        /// <param name="stageGeneration">The authorization stage generation.</param>
        /// <param name="flags">The command flags produced by this frame.</param>
        internal void Enqueue(in UiInputFrame frame, uint stageGeneration, UiLoginCommandFlags flags)
        {
            if (!frame.IsValid || flags == UiLoginCommandFlags.None)
            {
                return;
            }
            if (_hasCommand
                && _frame == frame.Frame
                && _inputGeneration == frame.Generation
                && _stageGeneration == stageGeneration)
            {
                _flags |= flags;
                return;
            }

            _frame = frame.Frame;
            _inputGeneration = frame.Generation;
            _stageGeneration = stageGeneration;
            _flags = flags;
            _hasCommand = true;
        }

        /// <summary>Consumes the pending command when it belongs to the given frame and stage.</summary>
        /// <param name="frame">The currently published input frame.</param>
        /// <param name="stageGeneration">The current authorization stage generation.</param>
        /// <returns>The consumed flags, or <see cref="UiLoginCommandFlags.None"/> when the command is stale.</returns>
        internal UiLoginCommandFlags Consume(in UiInputFrame frame, uint stageGeneration)
        {
            if (!_hasCommand
                || !frame.IsValid
                || _frame != frame.Frame
                || _inputGeneration != frame.Generation
                || _stageGeneration != stageGeneration)
            {
                Clear();
                return UiLoginCommandFlags.None;
            }

            var flags = _flags;
            Clear();
            return flags;
        }

        /// <summary>Drops a pending command whose frame is no longer the currently published frame.</summary>
        /// <param name="frame">The currently published input frame.</param>
        internal void Expire(in UiInputFrame frame)
        {
            if (!_hasCommand)
            {
                return;
            }
            if (!frame.IsValid || _frame != frame.Frame || _inputGeneration != frame.Generation)
            {
                Clear();
            }
        }

        /// <summary>Clears the pending command, for example when the authorization stage changes.</summary>
        internal void Clear()
        {
            _frame = 0;
            _inputGeneration = 0;
            _stageGeneration = 0;
            _flags = UiLoginCommandFlags.None;
            _hasCommand = false;
        }
    }
}
