using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CaeGlobals;
using CaeMesh;
using CaeModel;
using PrePoMax.Commands;

namespace PrePoMax
{
    public partial class Controller
    {
        public bool ReloadGeometryCommand(string path, string[] partMap = null, string[] removeParts = null, bool review = false)
            => _commands.AddAndExecute(new CReloadGeometry(path, partMap, removeParts, review));

        internal bool ReloadGeometry(string path, bool review, ref string[] partMap, ref string[] removeParts)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (!File.Exists(path)) throw new FileNotFoundException(path);
            if (ext != ".stl" && ext != ".step" && ext != ".stp")
                throw new CaeException(UiText.Get("Choose a STEP, STP or STL file."));
            if (_model?.Geometry == null || _model.Geometry.Parts.Count == 0)
                throw new CaeException(UiText.Get("There is no geometry to replace."));
            var original = _model;
            var oldView = CurrentView;
            var staged = original.DeepCopy() ?? throw new CaeException(UiText.Get("Could not copy the model."));
            var geometry = new FeMesh(MeshRepresentation.Geometry);
            try
            {
                _model = staged;
                var old = staged.Geometry;
                staged.Geometry = geometry;
                ClearErrors();
                ClearWarnings();
                if (ext == ".stl") staged.ImportGeometryFromStlFile(path);
                else ImportCADAssemblyFile(path, "STEP_ASSEMBLY_SPLIT_TO_COMPOUNDS");
                if (GetNumberOfErrors() > 0) throw new CaeException(string.Join(Environment.NewLine, _errors));
                if (review)
                {
                    var suggestions = new GeometryReloadMatcher(old, geometry).MatchParts(partial: true);
                    _model = original;
                    var choice = _form.InvokeIfRequired(() =>
                    {
                        using var dialog = new FrmReloadParts(old, geometry, suggestions);
                        return dialog.ShowDialog(_form) == System.Windows.Forms.DialogResult.OK ? dialog.Selection : null;
                    });
                    if (choice == null)
                    {
                        foreach (var p in geometry.Parts.Values.OfType<GeometryPart>()) p.ReleaseLiveShape();
                        return false;
                    }
                    _model = staged;
                    partMap = choice.Item1;
                    removeParts = choice.Item2;
                }
                ApplyReloadParts(old, geometry, partMap, removeParts);
                var matching = new GeometryReloadMatcher(old, geometry);
                foreach (var item in old.MeshSetupItems.Values)
                {
                    RemapSetup(item, matching);
                    geometry.MeshSetupItems.Add(item.Name, item);
                }
                geometry.MeshSetupItems.RestoreItemLayout(old.MeshSetupItems.GetItemLayoutSnapshot());

                var mesh = staged.Mesh;
                string[] meshed = old.Parts.Keys.Where(mesh.Parts.ContainsKey).ToArray();
                if (meshed.Length != mesh.Parts.Count || meshed.Any(name =>
                    old.Parts[name].PartId != mesh.Parts[name].PartId ||
                    mesh.Parts[name].GeometryToMeshTransform?.IsIdentity == false))
                    throw new CaeException(UiText.Get("Mesh parts must correspond to the geometry before reloading."));
                var fromMesh = meshed.Length == 0 ? null : new GeometryReloadMatcher(mesh, geometry);
                if (fromMesh != null)
                {
                    CurrentView = ViewGeometryModelResults.Model;
                    ClearSelectionBuffer();
                }
                foreach (var region in ReloadRegions(mesh, true).Distinct())
                    CaptureReloadRegion(region, fromMesh, matching);
                if (meshed.Length > 0) mesh.RemoveParts(meshed, out _, true);
                ClearAllSelection();
                UpdateAfterImport(ext);
                CheckAndUpdateModelValidity();
                _form.RegenerateTree();
            }
            catch
            {
                _model = original;
                foreach (var p in geometry.Parts.Values.OfType<GeometryPart>()) p.ReleaseLiveShape();
                _currentView = oldView;
                _form.SetCurrentView(oldView);
                UpdateAfterPartsChanged();
                _form.RegenerateTree();
                Redraw();
                throw;
            }
            foreach (var p in original.Geometry.Parts.Values.OfType<GeometryPart>()) p.ReleaseLiveShape();
            return true;
        }

        private static void ApplyReloadParts(FeMesh old, FeMesh geometry, string[] map, string[] removed)
        {
            var incoming = geometry.Parts.Values.Cast<GeometryPart>().ToArray();
            if (map == null)
            {
                var exact = new GeometryReloadMatcher(old, geometry).MatchParts();
                map = incoming.Select(p => exact[p.Name]).ToArray();
            }
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (map.Length != incoming.Length || old.Parts.Values.Concat(incoming).Any(p =>
                    p is not GeometryPart gp || gp is CompoundGeometryPart || gp.HasShellSubParts) ||
                (removed ?? Array.Empty<string>()).Concat(map.Where(n => n != "+" && n != "-"))
                    .Any(n => !old.Parts.ContainsKey(n) || !used.Add(n)))
                throw new CaeException(UiText.Get("Check the part mapping. Use each simple part only once."));

            var keep = old.Parts.Keys.Where(n => !used.Contains(n)).ToArray();
            var skip = incoming.Where((p, i) => map[i] == "-").Select(p => p.Name).ToArray();
            if (keep.Length == 0 && skip.Length == incoming.Length)
                throw new CaeException(UiText.Get("Keep at least one part."));
            if (skip.Length > 0) geometry.RemoveParts(skip, out _, false);
            // Reserve even deleted names and IDs so old selections cannot bind to unrelated additions.
            var reserved = new HashSet<string>(old.Parts.Keys, StringComparer.OrdinalIgnoreCase);
            int nextId = old.GetMaxPartId();
            geometry.Parts.Clear();
            for (int i = 0; i < incoming.Length; i++)
            {
                var part = incoming[i];
                if (map[i] == "-") continue;
                if (map[i] == "+")
                {
                    if (reserved.Contains(part.Name)) part.Name = reserved.GetNextNumberedKey(NamedClass.GetNameWithoutLastValue(part.Name));
                    reserved.Add(part.Name);
                    geometry.Parts.Add(part.Name, part);
                    geometry.ChangePartId(part.Name, ++nextId);
                    continue;
                }
                var prior = (GeometryPart)old.Parts[map[i]];
                part.Name = prior.Name;
                part.Color = prior.Color;
                part.Visible = prior.Visible;
                part.Active = prior.Active;
                part.AddElementTypeEnums(prior.GetElementTypeEnums());
                geometry.Parts.Add(part.Name, part);
                geometry.ChangePartId(part.Name, prior.PartId);
            }
            if (keep.Length > 0)
            {
                geometry.AddPartsFromMesh(old, keep, null, null, false);
                foreach (string name in keep) geometry.Parts[name].Color = old.Parts[name].Color;
            }
            geometry.Parts.RestoreItemLayout(old.Parts.GetItemLayoutSnapshot());
        }

        private static void RemapSetup(MeshSetupItem item, GeometryReloadMatcher matcher)
        {
            if (item.CreationIds == null || item.CreationIds.Length == 0) return;
            bool parts = item.CreationIds.All(id => FeMesh.GetPartIdFromGeometryId(id) == id);
            if (parts)
            {
                if (item.CreationIds.Any(id => !matcher.HasPart(id)))
                {
                    item.CreationIds = Array.Empty<int>();
                    item.Valid = false;
                }
                if (item.CreationData?.SelectItem == vtkSelectItem.Part)
                {
                    item.CreationData.Clear();
                    item.CreationData.Add(new SelectionNodeIds(vtkSelectOperation.None, false, item.CreationIds));
                }
                return;
            }
            item.CreationIds = MapRegion(item.CreationIds, matcher);
            item.Valid = item.CreationIds.Length > 0;
            if (item.CreationData == null) return;
            item.CreationData.Clear();
            item.CreationData.Add(new SelectionNodeIds(vtkSelectOperation.None, false, item.CreationIds, true));
        }

        internal static int[] MapRegion(int[] ids, GeometryReloadMatcher matcher)
        {
            if (ids == null || matcher == null) return Array.Empty<int>();
            var result = new int[ids.Length];
            for (int i = 0; i < ids.Length; i++)
            {
                int? mapped = matcher.Map(ids[i]);
                // Do not silently reduce a load to just the faces which survived.
                if (!mapped.HasValue) return Array.Empty<int>();
                result[i] = mapped.Value;
            }
            return result;
        }

        private static IEnumerable<Selection> ReloadRegions(FeMesh mesh, bool capture = false)
        {
            foreach (var set in mesh.NodeSets.Values)
            {
                if (set.CreationData == null || (!capture && !HasReloadIds(set.CreationData))) continue;
                if (set.ParentMultiRegion != null) set.ParentMultiRegion.CreationData = set.CreationData;
                yield return set.CreationData;
            }
            foreach (var set in mesh.ElementSets.Values)
            {
                if (set.CreationData == null || (!capture && !HasReloadIds(set.CreationData))) continue;
                if (set.ParentMultiRegion != null) set.ParentMultiRegion.CreationData = set.CreationData;
                yield return set.CreationData;
            }
            foreach (var face in mesh.Surfaces.Values)
            {
                if (face.CreationData == null || (!capture && !HasReloadIds(face.CreationData))) continue;
                if (face.ParentMultiRegion != null) face.ParentMultiRegion.CreationData = face.CreationData;
                if (face.ParentMasterMultiRegion != null) face.ParentMasterMultiRegion.MasterCreationData = face.CreationData;
                if (face.ParentSlaveMultiRegion != null) face.ParentSlaveMultiRegion.SlaveCreationData = face.CreationData;
                yield return face.CreationData;
            }
        }

        private static bool HasReloadIds(Selection selection) =>
            selection.Nodes.Any(node => node is SelectionNodeIds ids && ids.ReloadGeometryIds != null);

        private void CaptureReloadRegion(Selection selection, GeometryReloadMatcher fromMesh, GeometryReloadMatcher fromGeometry)
        {
            if (selection.SelectItem == vtkSelectItem.Part) return;
            var saved = _selection;
            var nodes = new List<SelectionNode>();
            try
            {
                _selection = selection;
                foreach (var node in selection.Nodes)
                {
                    int[] ids = null;
                    if (node is SelectionNodeIds explicitIds && explicitIds.IsGeometryBased)
                        ids = explicitIds.ReloadGeometryIds != null
                            ? MapRegion(explicitIds.ReloadGeometryIds, fromGeometry)
                            : MapRegion(explicitIds.ItemIds, fromMesh);
                    else if (node is SelectionNodeMouse mouse && mouse.IsGeometryBased)
                        ids = MapReloadPick(mouse, fromMesh, fromGeometry);
                    if (ids == null || ids.Length == 0)
                    {
                        nodes.Clear();
                        nodes.Add(new SelectionNodeIds(vtkSelectOperation.None, false, Array.Empty<int>(), true)
                            { ReloadGeometryIds = Array.Empty<int>() });
                        break;
                    }
                    nodes.Add(new SelectionNodeIds(node.SelectOperation, false, Array.Empty<int>(), true)
                        { ReloadGeometryIds = ids });
                }
                selection.Nodes = nodes;
            }
            finally { _selection = saved; }
        }

        private int[] MapReloadPick(SelectionNodeMouse mouse, GeometryReloadMatcher fromMesh,
                                    GeometryReloadMatcher fromGeometry)
        {
            // ApplyReloadParts keeps the old ID on the confirmed replacement. A whole-part
            // click already identifies it, even if the old point now lies on another solid.
            int[] parts = mouse.PartIds;
            if (mouse.PickedPoint != null && parts?.Length == 1)
            {
                if (!fromGeometry.HasPart(parts[0])) return Array.Empty<int>();
                if (mouse.SelectBy == vtkSelectBy.GeometryPart)
                {
                    int id = FeMesh.GetGeometryId(0, (int)GeometryType.Part, parts[0]);
                    return MapRegion(new[] { id }, fromGeometry);
                }
            }
            if (fromMesh == null) return Array.Empty<int>();

            // Resolve finer picks on the old mesh only within their recorded parts.
            // A box or a multi-part restriction is a search domain, not a list of hits.
            bool restricted = mouse.PartIdsGiven;
            try
            {
                if (parts?.Length > 0) mouse.PartIdsGiven = true;
                int[] ids = GetIdsFromSelectionNodeMouse(mouse);
                if (parts?.Length > 0 && ids.Any(id => !parts.Contains(FeMesh.GetPartIdFromGeometryId(id))))
                    return Array.Empty<int>();
                return MapRegion(ids, fromMesh);
            }
            finally { mouse.PartIdsGiven = restricted; }
        }

        // Mesh generators can number the very same faces differently. Resolve again after each mesh import.
        private void ResolveReloadedRegions()
        {
            var matcher = new GeometryReloadMatcher(_model.Geometry, _model.Mesh);
            foreach (var selection in ReloadRegions(_model.Mesh))
            {
                var nodes = selection.Nodes.OfType<SelectionNodeIds>().Where(n => n.ReloadGeometryIds != null).ToArray();
                if (nodes.Length == 0) continue;
                foreach (var node in nodes) node.ItemIds = MapRegion(node.ReloadGeometryIds, matcher);
                if (nodes.Any(node => node.ItemIds.Length == 0))
                    foreach (var node in nodes) node.ItemIds = Array.Empty<int>();
            }
        }
    }
}
