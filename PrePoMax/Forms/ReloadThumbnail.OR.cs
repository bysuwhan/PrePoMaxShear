using System;
using System.Drawing;
using System.Linq;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Numerics;
using CaeMesh;

namespace PrePoMax
{
    internal sealed class ReloadThumbnail
    {
        // Orthographic software rasterization keeps thumbnails independent of the live VTK scene.
        private readonly int _width, _height;
        private readonly Dictionary<int, Vector3> _points;
        private readonly int[] _colors;
        private readonly float[] _depth;

        internal static Bitmap Render(FeMesh mesh, BasePart part)
        {
            var preview = new ReloadThumbnail(mesh, part, default);
            FitAndDraw(new[] { preview }, new[] { new[] { part } });
            return preview.RenderSelection(null);
        }

        internal static ReloadThumbnail[] CreatePair(FeMesh current, FeMesh incoming)
        {
            // A common origin preserves the relative positions even when the first nodes differ.
            var origin = current.Nodes.Values.FirstOrDefault();
            var views = new[] { new ReloadThumbnail(current, null, origin), new ReloadThumbnail(incoming, null, origin) };
            FitAndDraw(views, new[] { current.Parts.Values.ToArray(), incoming.Parts.Values.ToArray() });
            return views;
        }

        private ReloadThumbnail(FeMesh mesh, BasePart single, FeNode origin)
        {
            bool overview = single == null;
            _width = overview ? 840 : 192;
            _height = overview ? 404 : 192;
            _colors = new int[_width * _height];
            _depth = Enumerable.Repeat(float.NegativeInfinity, _colors.Length).ToArray();
            var parts = overview ? mesh.Parts.Values.ToArray() : new[] { single };
            var ids = parts.SelectMany(p => p.NodeLabels).Distinct().ToArray();
            if (!overview && ids.Length > 0) origin = mesh.Nodes[ids[0]];
            // Use the same Y-up convention for the isometric assembly and trimetric parts.
            var eye = Vector3.Normalize(overview ? Vector3.One : new Vector3(4, 6, 8));
            var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, eye));
            var down = Vector3.Cross(right, eye);
            _points = ids.ToDictionary(id => id, id =>
            {
                var n = mesh.Nodes[id];
                var v = new Vector3((float)(n.X - origin.X), (float)(n.Y - origin.Y), (float)(n.Z - origin.Z));
                return new Vector3(Vector3.Dot(v, right), Vector3.Dot(v, down), Vector3.Dot(v, eye));
            });
        }

        private static void FitAndDraw(ReloadThumbnail[] views, BasePart[][] parts)
        {
            // Fit once to the joint projected bounds. The larger model determines the scale
            // unless the revision extends outside it, in which case keep both fully visible.
            var points = views.SelectMany(view => view._points.Values);
            var min = points.Aggregate(new Vector3(float.PositiveInfinity), Vector3.Min);
            var max = points.Aggregate(new Vector3(float.NegativeInfinity), Vector3.Max);
            if (!float.IsFinite(min.X)) return;
            int width = views[0]._width, height = views[0]._height;
            float scale = Math.Min((width - 16) / Math.Max(1e-15f, max.X - min.X),
                                   (height - 16) / Math.Max(1e-15f, max.Y - min.Y));
            var center = (min + max) / 2;
            var offset = new Vector3(width / 2, height / 2, 0);
            for (int i = 0; i < views.Length; i++)
            {
                var view = views[i];
                foreach (int id in view._points.Keys)
                    view._points[id] = (view._points[id] - center) * scale + offset;
                view.DrawParts(parts[i], view._colors, view._depth, false);
            }
        }

        internal Bitmap RenderSelection(BasePart selected, bool dimAll = false)
        {
            int[] pixels = _colors;
            if (dimAll)
            {
                pixels = new int[_colors.Length];
                for (int i = 0; i < pixels.Length; i++) pixels[i] = Dim(_colors[i]);
            }
            else if (selected != null)
            {
                // Render the selected part separately so it remains visible behind other solids.
                pixels = new int[_colors.Length];
                var depth = Enumerable.Repeat(float.NegativeInfinity, pixels.Length).ToArray();
                DrawParts(new[] { selected }, pixels, depth, true);
                for (int i = 0; i < pixels.Length; i++)
                {
                    if (_colors[i] == 0) continue;
                    if (pixels[i] == 0) pixels[i] = Dim(_colors[i]);
                    else if (depth[i] < _depth[i])
                    {
                        var blue = Color.FromArgb(pixels[i]);
                        var front = Color.FromArgb(_colors[i]);
                        pixels[i] = Color.FromArgb((3 * blue.R + front.R) / 4, (3 * blue.G + front.G) / 4,
                                                  (3 * blue.B + front.B) / 4).ToArgb();
                    }
                }
            }
            var image = new Bitmap(_width, _height, PixelFormat.Format32bppArgb);
            var data = image.LockBits(new Rectangle(0, 0, _width, _height), ImageLockMode.WriteOnly, image.PixelFormat);
            try { Marshal.Copy(pixels, 0, data.Scan0, pixels.Length); }
            finally { image.UnlockBits(data); }
            return image;
        }

        private static int Dim(int color) => color == 0 ? 0 : (color & 0xffffff) | (72 << 24);

        private void DrawParts(BasePart[] parts, int[] pixels, float[] depth, bool highlight)
        {
            var points = _points;
            var light = Vector3.Normalize(new Vector3(-0.4f, -0.6f, 1));
            var faces = new int[pixels.Length];
            int face = 0;
            Color color = default;
            foreach (var part in parts)
            {
                color = highlight ? Color.FromArgb(18, 133, 255) : part.Color;
                if (color.A == 0 || color.GetBrightness() < 0.12f) color = Color.SteelBlue;
                var vis = part.Visualization;
                var groups = vis.CellIdsByFace;
                if (groups == null || groups.Length == 0)
                {
                    face++;
                    foreach (var cell in vis.Cells) DrawCell(cell);
                }
                else foreach (var group in groups)
                {
                    face++;
                    foreach (int index in group) DrawCell(vis.Cells[index]);
                }
            }
            // Compare visible face IDs after depth testing, never the tessellation edges.
            int ink = (highlight ? Color.FromArgb(5, 39, 94) : Color.FromArgb(34, 42, 50)).ToArgb();
            for (int y = 2; y < _height - 2; y++)
            for (int x = 2; x < _width - 2; x++)
            {
                int i = y * _width + x, id = faces[i];
                if (id == 0) continue;
                if (faces[i - 1] != id || faces[i + 1] != id ||
                    faces[i - _width] != id || faces[i + _width] != id ||
                    faces[i - 2] == 0 || faces[i + 2] == 0 ||
                    faces[i - 2 * _width] == 0 || faces[i + 2 * _width] == 0)
                    pixels[i] = ink;
            }

            void DrawCell(int[] cell)
            {
                if (cell.Length < 3) return;
                Triangle(points[cell[0]], points[cell[1]], points[cell[2]]);
                if (cell.Length is 4 or 8) Triangle(points[cell[0]], points[cell[2]], points[cell[3]]);
            }
            void Triangle(Vector3 a, Vector3 b, Vector3 c)
            {
                var u = b - a;
                var v = c - a;
                var normal = Vector3.Cross(u, v);
                if (Math.Abs(normal.Z) < 1e-7f) return;
                float shade = 0.48f + 0.52f * Math.Abs(Vector3.Dot(Vector3.Normalize(normal), light));
                var fill = Color.FromArgb((int)(color.R * shade), (int)(color.G * shade), (int)(color.B * shade));
                var lo = Vector3.Min(a, Vector3.Min(b, c));
                var hi = Vector3.Max(a, Vector3.Max(b, c));
                for (int y = Math.Max(0, (int)lo.Y); y <= Math.Min(_height - 1, hi.Y); y++)
                for (int x = Math.Max(0, (int)lo.X); x <= Math.Min(_width - 1, hi.X); x++)
                {
                    float s = ((x - a.X) * v.Y - (y - a.Y) * v.X) / normal.Z;
                    float t = ((y - a.Y) * u.X - (x - a.X) * u.Y) / normal.Z;
                    if (s < 0 || t < 0 || s + t > 1) continue;
                    float z = a.Z + s * u.Z + t * v.Z;
                    if (z <= depth[y * _width + x]) continue;
                    depth[y * _width + x] = z;
                    faces[y * _width + x] = face;
                    pixels[y * _width + x] = fill.ToArgb();
                }
            }
        }
    }
}
