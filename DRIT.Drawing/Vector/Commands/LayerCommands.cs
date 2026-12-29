using DRIT.Drawing.Drawing2D;

namespace DRIT.Drawing.Vector.Commands
{
    /// <summary>
    /// Begins a layer (see <see cref="Graphics.BeginLayer"/>): what is recorded until the matching <see cref="EndLayerCommand"/> is composited as one object with the
    /// opacity and the mask of <see cref="Options"/>.
    /// </summary>
    public sealed class BeginLayerCommand : DrawingCommand
    {
        /// <summary>Creates the command; the options are copied (a mask brush is cloned), so changing <paramref name="options"/> later does not change the command.</summary>
        public BeginLayerCommand(LayerOptions options)
        {
            Options = (options ?? throw new System.ArgumentNullException(nameof(options))).Clone();
        }

        /// <summary>How the layer is composited.</summary>
        public LayerOptions Options { get; }

        internal override void Replay(IDrawingContext ctx)
            => ctx.BeginLayer(Options);

        /// <inheritdoc/>
        public override DrawingCommand Clone()
            => new BeginLayerCommand(Options);
    }

    /// <summary>Ends the innermost layer that a <see cref="BeginLayerCommand"/> began.</summary>
    public sealed class EndLayerCommand : DrawingCommand
    {
        /// <summary>Creates the command.</summary>
        public EndLayerCommand()
        {
        }

        internal override void Replay(IDrawingContext ctx)
            => ctx.EndLayer();

        /// <inheritdoc/>
        public override DrawingCommand Clone()
            => new EndLayerCommand();
    }
}
