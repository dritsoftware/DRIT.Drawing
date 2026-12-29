using System.Collections.Generic;
using DRIT.Drawing.Rendering;
using DRIT.Drawing.Vector.Commands;

namespace DRIT.Drawing.Vector
{
    /// <summary>
    /// What one replay of a scene has to remember between commands: the token that each <see cref="SaveStateCommand"/> got from the target, for the <see cref="RestoreStateCommand"/> that pairs
    /// with it. It belongs to the replay and not to the commands, so a scene can be replayed again while it is being replayed, or on two threads.
    /// </summary>
    internal sealed class ReplayState
    {
        internal Dictionary<SaveStateCommand, GraphicsState> Tokens { get; } = new Dictionary<SaveStateCommand, GraphicsState>();
    }
}
