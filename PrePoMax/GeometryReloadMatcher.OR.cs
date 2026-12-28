using System;
using System.Collections.Generic;
using System.Linq;
using CaeGlobals;
using CaeMesh;

namespace PrePoMax
{
    // Compare in model coordinates. A match must be unique in both directions.
    internal sealed class GeometryReloadMatcher
    {
        private readonly FeMesh _source, _target;
        private readonly Dictionary<(bool, int), Box> _boxes = new();
        private readonly Dictionary<int, int?> _matches = new();

        internal GeometryReloadMatcher(FeMesh source, FeMesh target)
        {
            _source = source;
            _target = target;
        }

        private sealed class Box
        {
            internal readonly double[] Center = new double[3], Span = new double[3];
            internal readonly double Size;
            internal readonly double Measure;
            private readonly FeNode? _planeNormal;

            internal Box(FeMesh mesh, int id)
            {
                int[] key = FeMesh.GetItemTypePartIdsFromGeometryId(id);
                var part = mesh.GetPartFromId(key[2]);
                var type = (GeometryType)key[1];
                var nodes = type == GeometryType.Part ? part.NodeLabels : mesh.GetNodeIdsFromGeometryId(id);
                if (nodes.Length == 0) return;
                double[] min = mesh.Nodes[nodes[0]].Coor, max = (double[])min.Clone();
                foreach (int n in nodes)
                {
                    FeNode p = mesh.Nodes[n];
                    min[0] = Math.Min(min[0], p.X); max[0] = Math.Max(max[0], p.X);
                    min[1] = Math.Min(min[1], p.Y); max[1] = Math.Max(max[1], p.Y);
                    min[2] = Math.Min(min[2], p.Z); max[2] = Math.Max(max[2], p.Z);
                }
                for (int i = 0; i < 3; i++)
                {
                    Center[i] = (min[i] + max[i]) / 2;
                    Span[i] = max[i] - min[i];
                }
                Size = Math.Sqrt(Span.Sum(x => x * x));
                var vis = part.Visualization;
                if (type.IsEdge()) Measure = vis.EdgeLengths?[key[0]] ?? 0;
                else if (type.IsSurface())
                {
                    Measure = vis.FaceAreas?[key[0]] ?? 0;
                    // A thin wall can have two otherwise indistinguishable parallel faces.
                    foreach (var cell in vis.CellIdsByFace[key[0]])
                    {
                        var n = mesh.ComputeNormalFromFaceCellIndices(vis.Cells[cell]);
                        if (_planeNormal.HasValue && Dot(_planeNormal.Value, n) < 0.99999)
                        {
                            _planeNormal = null;
                            break;
                        }
                        _planeNormal = n;
                    }
                }
            }

            private static double Dot(FeNode a, FeNode b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

            internal double Distance(Box other, double partSize)
            {
                if (_planeNormal.HasValue && other._planeNormal.HasValue &&
                    Dot(_planeNormal.Value, other._planeNormal.Value) < 0.97) return double.PositiveInfinity;
                double scale = Math.Max(Math.Max(Size, other.Size), partSize * 0.02);
                if (scale <= 0) return double.PositiveInfinity;
                double d = 0;
                for (int i = 0; i < 3; i++)
                {
                    double offset = (Center[i] - other.Center[i]) / scale;
                    double extent = (Span[i] - other.Span[i]) / scale;
                    d += 4 * offset * offset + extent * extent;
                }
                if (Measure > 0 && other.Measure > 0)
                    d += Math.Pow((Measure - other.Measure) / Math.Max(Measure, other.Measure), 2);
                return Math.Sqrt(d);
            }
        }

        private Box Bounds(bool old, int id)
        {
            if (!_boxes.TryGetValue((old, id), out var box))
                _boxes[(old, id)] = box = new Box(old ? _source : _target, id);
            return box;
        }

        private static int PartKey(BasePart p) => FeMesh.GetGeometryId(0, (int)GeometryType.Part, p.PartId);

        internal Dictionary<string, string> MatchParts(bool partial = false)
        {
            var names = new Dictionary<string, string>();
            var before = _source.Parts.Values.ToArray();
            var after = _target.Parts.Values.ToArray();
            if ((partial || before.Length == after.Length) && before.Length > 0 && after.Length > 0 &&
                before.Concat(after).All(p => p is GeometryPart gp && !(gp is CompoundGeometryPart) && !gp.HasShellSubParts))
            {
                foreach (var part in before)
                {
                    var match = NearestPart(part, true, after);
                    if (match == null || NearestPart(match, false, before) != part) continue;
                    names.Add(match.Name, part.Name);
                }
                if (partial || names.Count == before.Length) return names;
            }
            throw new CaeException(UiText.Get("Cannot uniquely match all parts. Check part count, type, position and units."));
        }

        private BasePart NearestPart(BasePart part, bool old, BasePart[] candidates)
        {
            var box = Bounds(old, PartKey(part));
            var ranked = candidates.Where(p => p.PartType == part.PartType)
                .Select(p => (part: p, score: box.Distance(Bounds(!old, PartKey(p)), box.Size)))
                .OrderBy(x => x.score).Take(2).ToArray();
            if (ranked.Length == 0 || ranked[0].score > 0.35 ||
                (ranked.Length > 1 && ranked[1].score - ranked[0].score < 0.025)) return null;
            return ranked[0].part;
        }

        internal bool HasPart(int id) => _target.GetPartFromId(id) != null;

        internal int? Map(int id)
        {
            if (_matches.TryGetValue(id, out int? mapped)) return mapped;
            int? candidate = Best(id, true);
            return _matches[id] = candidate.HasValue && Best(candidate.Value, false) == id ? candidate : null;
        }

        private int? Best(int id, bool old)
        {
            int[] key = FeMesh.GetItemTypePartIdsFromGeometryId(id);
            var type = (GeometryType)key[1];
            var from = (old ? _source : _target).GetPartFromId(key[2]);
            var to = (old ? _target : _source).GetPartFromId(key[2]);
            if (from == null || to == null) return null;
            if (type == GeometryType.Part) return id;
            if (key[0] < 0 || key[0] >= Count(from, type)) return null;
            var box = Bounds(old, id);
            double size = Bounds(old, PartKey(from)).Size;
            double best = double.PositiveInfinity, second = double.PositiveInfinity;
            int? result = null;
            int count = Count(to, type);
            for (int i = 0; i < count; ++i)
            {
                int candidate = FeMesh.GetGeometryId(i, key[1], key[2]);
                double score = box.Distance(Bounds(!old, candidate), size);
                if (score < best)
                {
                    second = best;
                    best = score;
                    result = candidate;
                }
                else if (score < second) second = score;
            }
            return best <= 0.24 && second - best > 0.02 ? result : null;
        }

        private static int Count(BasePart part, GeometryType type)
        {
            var vis = part.Visualization;
            if (type == GeometryType.Vertex) return vis.VertexNodeIds?.Length ?? 0;
            if (type.IsEdge()) return vis.EdgeCellIdsByEdge?.Length ?? 0;
            if (type.IsSurface()) return vis.CellIdsByFace?.Length ?? 0;
            return 0;
        }
    }
}
