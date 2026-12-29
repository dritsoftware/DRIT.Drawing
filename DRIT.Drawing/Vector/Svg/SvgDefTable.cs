using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using DRIT.Drawing.Brushes;
using DRIT.Drawing.Colors;
using DRIT.Drawing.Drawing2D;
using DRIT.Drawing.Geometry;

namespace DRIT.Drawing.Vector.Svg
{
    /// <summary>
    /// Collects unique SVG definitions (gradients, patterns, clip paths) during
    /// the def-collection pass and assigns stable ids. Brushes and clips are
    /// deduplicated by value so identical objects share one def.
    /// </summary>
    internal sealed class SvgDefTable
    {
        private readonly List<SvgDef> _defs = new List<SvgDef>();
        private readonly Dictionary<string, SvgDef> _byKey = new Dictionary<string, SvgDef>();
        private int _gradientCounter;
        private int _patternCounter;
        private int _clipCounter;
        private int _maskCounter;

        public IReadOnlyList<SvgDef> Defs => _defs;

        /// <summary>A new id for a <c>&lt;mask&gt;</c>: unique in the document, whichever drawing context writes it (a pattern's scene is written by a context of its own).</summary>
        public string NextMaskId() => "mask" + (++_maskCounter);

        /// <summary>
        /// Registers a brush and returns the id to reference it (via
        /// <c>url(#id)</c>). Solid brushes return null (inlined as a color).
        /// </summary>
        public string? RegisterBrush(Brush brush)
        {
            if (brush == null) return null;

            switch (brush)
            {
                case SolidBrush sb:
                    return null; // inline color, no def

                case LinearGradientBrush lg:
                    return RegisterGradient(lg);

                case PathGradientBrush pg:
                    return RegisterRadialGradient(pg);

                case RadialGradientBrush rg:
                    return RegisterRadialGradient(rg);

                case HatchBrush hb:
                    return RegisterHatchPattern(hb);

                case TextureBrush tb:
                    return RegisterTexturePattern(tb);

                default:
                    return null;
            }
        }

        /// <summary>
        /// Registers a clip path derived from a <see cref="Region"/> or
        /// <see cref="GraphicsPath"/> and returns the clip id.
        /// </summary>
        public string RegisterClip(Region? region, GraphicsPath? path)
        {
            string key = "clip:" + BuildClipKey(region, path);
            if (_byKey.TryGetValue(key, out var existing))
                return existing.Id;

            string id = "clip" + (++_clipCounter);
            var def = new SvgDef(id, SvgDefKind.ClipPath, key, region, path);
            _byKey[key] = def;
            _defs.Add(def);
            return id;
        }

        // ── Brush registration ────────────────────────────────────────────────

        private string RegisterGradient(LinearGradientBrush lg)
        {
            string key = "lg:" + BuildLinearGradientKey(lg);
            if (_byKey.TryGetValue(key, out var existing))
                return existing.Id;

            string id = "grad" + (++_gradientCounter);
            var def = new SvgDef(id, SvgDefKind.LinearGradient, key, lg, null);
            _byKey[key] = def;
            _defs.Add(def);
            return id;
        }

        private string RegisterRadialGradient(RadialGradientBrush rg)
        {
            string key = "rg2:" + rg.CacheKey();
            if (_byKey.TryGetValue(key, out var existing))
                return existing.Id;

            string id = "grad" + (++_gradientCounter);
            var def = new SvgDef(id, SvgDefKind.RadialGradient, key, rg, null);
            _byKey[key] = def;
            _defs.Add(def);
            return id;
        }

        private string RegisterRadialGradient(PathGradientBrush pg)
        {
            string key = "rg:" + BuildRadialGradientKey(pg);
            if (_byKey.TryGetValue(key, out var existing))
                return existing.Id;

            string id = "grad" + (++_gradientCounter);
            var def = new SvgDef(id, SvgDefKind.RadialGradient, key, pg, null);
            _byKey[key] = def;
            _defs.Add(def);
            return id;
        }

        private string RegisterHatchPattern(HatchBrush hb)
        {
            string key = "hatch:" + (int)hb.HatchStyle + ":" + hb.ForegroundColor.ToArgb().ToString("X8")
                       + ":" + hb.BackgroundColor.ToArgb().ToString("X8");
            if (_byKey.TryGetValue(key, out var existing))
                return existing.Id;

            string id = "pat" + (++_patternCounter);
            var def = new SvgDef(id, SvgDefKind.HatchPattern, key, hb, null);
            _byKey[key] = def;
            _defs.Add(def);
            return id;
        }

        private int _sceneDepth;

        // A brush that holds a scene: the scene's own brushes and clips have to be defined as well, because its commands are written inside the pattern.
        private string RegisterScenePattern(TextureBrush tb)
        {
            var matrixKey = new StringBuilder();
            AppendMatrixKey(matrixKey, tb.Transform);
            var box = tb.SceneViewbox;
            string key = "scene:" + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(tb.Scene).ToString(CultureInfo.InvariantCulture)
                       + ":" + tb.SceneVersion.ToString(CultureInfo.InvariantCulture)
                       + ":" + box.X.ToString("R", CultureInfo.InvariantCulture) + "," + box.Y.ToString("R", CultureInfo.InvariantCulture)
                       + "," + box.Width.ToString("R", CultureInfo.InvariantCulture) + "," + box.Height.ToString("R", CultureInfo.InvariantCulture)
                       + ":" + (int)tb.WrapMode + ":" + matrixKey;
            if (_byKey.TryGetValue(key, out var existing))
                return existing.Id;

            if (_sceneDepth >= 4)
                throw new InvalidOperationException("A scene brush is used inside the scene it was made from.");

            _sceneDepth++;
            try
            {
                using (var collector = new SvgDefCollector(this, tb.Scene!.Width, tb.Scene.Height))
                    VectorScenePlayer.Play(tb.Scene.Scene, collector);
            }
            finally
            {
                _sceneDepth--;
            }

            string id = "pat" + (++_patternCounter);
            var def = new SvgDef(id, SvgDefKind.TexturePattern, key, tb, null);
            _byKey[key] = def;
            _defs.Add(def);
            return id;
        }

        private string RegisterTexturePattern(TextureBrush tb)
        {
            if (tb.Scene != null)
                return RegisterScenePattern(tb);

            var matrixKey = new StringBuilder();
            AppendMatrixKey(matrixKey, tb.Transform);
            string key = "tex:" + tb.Image.GetHashCode().ToString(CultureInfo.InvariantCulture)
                       + ":" + (int)tb.WrapMode + ":" + matrixKey;
            if (_byKey.TryGetValue(key, out var existing))
                return existing.Id;

            string id = "pat" + (++_patternCounter);
            var def = new SvgDef(id, SvgDefKind.TexturePattern, key, tb, null);
            _byKey[key] = def;
            _defs.Add(def);
            return id;
        }

        // ── Key builders ──────────────────────────────────────────────────────

        private static string BuildLinearGradientKey(LinearGradientBrush lg)
        {
            var sb = new StringBuilder();
            sb.Append(lg.Point1.X).Append(',').Append(lg.Point1.Y).Append(';');
            sb.Append(lg.Point2.X).Append(',').Append(lg.Point2.Y).Append(';');
            sb.Append((int)lg.WrapMode).Append(';');
            foreach (var c in lg.LinearColors)
                sb.Append(c.ToArgb().ToString("X8")).Append(',');
            var blend = lg.InterpolationColors;
            if (blend != null && blend.Colors.Length > 0)
            {
                for (int i = 0; i < blend.Colors.Length; i++)
                {
                    sb.Append(blend.Positions[i]).Append(':');
                    sb.Append(blend.Colors[i].ToArgb().ToString("X8")).Append(',');
                }
            }
            AppendMatrixKey(sb, lg.Transform);
            return sb.ToString();
        }

        private static string BuildRadialGradientKey(PathGradientBrush pg)
        {
            var sb = new StringBuilder();
            sb.Append(pg.CenterPoint.X).Append(',').Append(pg.CenterPoint.Y).Append(';');
            sb.Append(pg.CenterColor.ToArgb().ToString("X8")).Append(';');
            foreach (var c in pg.SurroundColors)
                sb.Append(c.ToArgb().ToString("X8")).Append(',');
            sb.Append(pg.FocusScales.X).Append(',').Append(pg.FocusScales.Y).Append(';');
            sb.Append((int)pg.WrapMode).Append(';');
            var rectangle = pg.Rectangle;
            sb.Append(rectangle.X).Append(',').Append(rectangle.Y).Append(',').Append(rectangle.Width).Append(',').Append(rectangle.Height).Append(';');
            var colors = pg.InterpolationColors;
            if (colors != null && colors.Colors.Length > 0)
            {
                for (int i = 0; i < colors.Colors.Length && i < colors.Positions.Length; i++)
                    sb.Append(colors.Positions[i]).Append(':').Append(colors.Colors[i].ToArgb().ToString("X8")).Append(',');
            }
            AppendMatrixKey(sb, pg.Transform);
            return sb.ToString();
        }

        private static string BuildClipKey(Region? region, GraphicsPath? path)
        {
            var sb = new StringBuilder();
            if (region != null)
            {
                sb.Append("r:").Append(SvgClipTree.Key(region)).Append(';');
            }
            if (path != null)
            {
                var pts = path.PathPoints;
                var types = path.PathTypes;
                sb.Append("p:").Append(pts.Length).Append(';');
                for (int i = 0; i < pts.Length; i++)
                    sb.Append(pts[i].X).Append(',').Append(pts[i].Y).Append(',').Append(types[i]).Append(';');
            }
            return sb.ToString();
        }

        private static void AppendMatrixKey(StringBuilder sb, Matrix m)
        {
            if (m == null) return;
            var e = m.Elements;
            for (int i = 0; i < e.Length; i++)
                sb.Append(e[i]).Append(',');
        }
    }

    internal enum SvgDefKind
    {
        LinearGradient,
        RadialGradient,
        HatchPattern,
        TexturePattern,
        ClipPath,
    }

    /// <summary>One registered SVG def entry.</summary>
    internal sealed class SvgDef
    {
        public string Id { get; }
        public SvgDefKind Kind { get; }
        public string Key { get; }
        public object? Source { get; }
        public GraphicsPath? ClipPath { get; }

        public SvgDef(string id, SvgDefKind kind, string key, object? source, GraphicsPath? clipPath)
        {
            Id = id; Kind = kind; Key = key; Source = source; ClipPath = clipPath;
        }
    }
}