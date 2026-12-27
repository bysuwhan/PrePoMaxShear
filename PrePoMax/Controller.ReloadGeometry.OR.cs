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
        public void ReloadGeometryCommand(string path) => _commands.AddAndExecute(new CReloadGeometry(path));

        internal void ReloadGeometry(string path)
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
                var names = new GeometryReloadMatcher(old, geometry).MatchParts();
                RestorePartProperties(old, geometry, names);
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
        }

        private static void RestorePartProperties(FeMesh old, FeMesh geometry, Dictionary<string, string> names)
        {
            var parts = geometry.Parts.Values.Cast<GeometryPart>().ToArray();
            geometry.Parts.Clear();
            foreach (var part in parts)
            {
                var prior = (GeometryPart)old.Parts[names[part.Name]];
                part.Name = prior.Name;
                part.Color = prior.Color;
                part.Visible = prior.Visible;
                part.Active = prior.Active;
                part.AddElementTypeEnums(prior.GetElementTypeEnums());
                geometry.Parts.Add(part.Name, part);
                geometry.ChangePartId(part.Name, prior.PartId);
            }
            geometry.Parts.RestoreItemLayout(old.Parts.GetItemLayoutSnapshot());
        }

        private static void RemapSetup(MeshSetupItem item, GeometryReloadMatcher matcher)
        {
            if (item.CreationIds == null || item.CreationIds.Length == 0) return;
            bool parts = item.CreationIds.All(id => FeMesh.GetPartIdFromGeometryId(id) == id);
            if (parts)
            {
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
                    else if (node is SelectionNodeMouse mouse && mouse.IsGeometryBased && fromMesh != null)
                        ids = MapRegion(GetIdsFromSelectionNodeMouse(mouse), fromMesh);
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
