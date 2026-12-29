namespace DRIT.Drawing.Vector
{
    /// <summary>
    /// Base class for one recorded drawing operation. Each subclass carries
    /// immutable, cloned state and a <see cref="Replay"/> that re-issues the
    /// operation onto any <see cref="IDrawingContext"/>.
    /// </summary>
    public abstract class DrawingCommand
    {
        /// <summary>
        /// Initializes a empty <see cref="DrawingCommand"/> instance.
        /// </summary>
        protected DrawingCommand()
        {
        }

/// <summary>
    /// Replays this command onto the specified drawing context.
    /// </summary>
    /// <param name="ctx">The target drawing context.</param>
    internal abstract void Replay(IDrawingContext ctx);

        /// <summary>
        /// Replays this command as a part of the replay that <paramref name="state"/> belongs to. A command that has to remember something between two commands (a save and its restore) keeps it
        /// in <paramref name="state"/>, never in itself, so that a scene can be replayed more than once at the same time (a replay inside a replay, on another thread).
        /// </summary>
        internal virtual void Replay(IDrawingContext ctx, ReplayState state) => Replay(ctx);

        /// <summary>
        /// Creates a deep copy of this command.
        /// </summary>
        /// <returns>A new <see cref="DrawingCommand"/> with the same state.</returns>
        public abstract DrawingCommand Clone();
    }
}