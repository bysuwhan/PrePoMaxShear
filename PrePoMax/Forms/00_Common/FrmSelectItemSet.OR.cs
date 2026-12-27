using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using CaeGlobals;
using CaeMesh;
using vtkControl;

namespace PrePoMax
{
    public partial class Controller
    {
        internal void RemoveSelectionRow(vtkSelectItem item, int id)
        {
            AppendRowRemoval(item, id);
            RunKeepingSelectionForUndo(() =>
            {
                HighlightSelection();
                _form.SelectionChanged();
            });
        }

        private void AppendRowRemoval(vtkSelectItem item, int id)
        {
            bool geometry = item is vtkSelectItem.Geometry or vtkSelectItem.GeometrySurface or
                                   vtkSelectItem.GeometryEdge or vtkSelectItem.GeometryVertex;
            if (item == vtkSelectItem.Part && _selection.IsGeometryBased())
            {
                geometry = true;
                id = FeMesh.GetGeometryId(0, (int)GeometryType.Part, id);
            }
            var remove = new SelectionNodeIds(vtkSelectOperation.Subtract, false, new[] { id },
                                              geometry, GeometrySelectMode);
            // Removing cannot exceed a pick limit. The normal single-pick path replaces
            // the entire history, so append the subtraction directly for Undo.
            _selection.Add(remove);
        }

        internal void PreviewSelectionRow(vtkSelectItem item, int[] ids, int index)
        {
            bool rendering = _form.RenderingOn;
            try
            {
                _form.RenderingOn = false;
                Clear3DSelection();
                int[] others = index < 0 ? ids : ids.Where((_, i) => i != index).ToArray();
                DrawSelectionItems(item, others, !HighlightSelectionBothSides, false);
                if (index >= 0) DrawRedSelectionRow(item, ids[index]);
            }
            finally { _form.RenderingOn = rendering; }
        }

        private void DrawRedSelectionRow(vtkSelectItem item, int id)
        {
            if (item == vtkSelectItem.Geometry)
            {
                item = (GeometryType)FeMesh.GetTypeIdFromGeometryId(id) switch
                {
                    GeometryType.Vertex => vtkSelectItem.GeometryVertex,
                    GeometryType.Edge or GeometryType.ShellEdgeSurface => vtkSelectItem.GeometryEdge,
                    _ when FeMesh.IsPartGeometryId(id) => vtkSelectItem.Part,
                    _ => vtkSelectItem.GeometrySurface
                };
                if (item == vtkSelectItem.Part) id = FeMesh.GetPartIdFromGeometryId(id);
            }
            if (item is vtkSelectItem.Element or vtkSelectItem.Part)
            {
                int[] elements = item == vtkSelectItem.Part ? DisplayedMesh.GetPartFromId(id).Labels : new[] { id };
                DrawElements("SelectionRow", elements, Color.Red, vtkRendererLayer.Selection, keepOwnColor: true, drawEdges: false);
                return;
            }
            bool nodes = item is vtkSelectItem.Node or vtkSelectItem.GeometryVertex;
            var data = new vtkMaxActorData();
            if (nodes)
            {
                int[] nodeIds = item == vtkSelectItem.Node ? new[] { id } : DisplayedMesh.GetNodeIdsFromGeometryId(id);
                data.Geometry.Nodes.Coor = nodeIds.Select(n => DisplayedMesh.GetDisplayNode(n).Coor).ToArray();
                data.NodeSize = _settings.Pre.HighlightNodeSymbolSize + 3;
            }
            else if (item == vtkSelectItem.GeometryEdge)
            {
                data = GetGeometryEdgeActorData(new[] { id });
                if (data == null) return;
            }
            else
            {
                int[][] cells = item == vtkSelectItem.Surface ? GetSurfaceCellsByFaceIds(new[] { id }, out _)
                                                              : GetSurfaceCellsByGeometryId(new[] { id }, out _);
                data.Geometry.Cells.CellNodeIds = cells;
                DisplayedMesh.GetSurfaceGeometry(cells, out data.Geometry.Nodes.Ids, out data.Geometry.Nodes.Coor,
                                                  out data.Geometry.Cells.Types);
                data.BackfaceCulling = false;
            }
            data.Name = "SelectionRow";
            data.Color = Color.Red;
            data.KeepOwnColor = true;
            data.Pickable = false;
            data.LineWidth = 4;
            data.Layer = vtkRendererLayer.Selection;
            ApplyLighting(data);
            if (nodes) _form.Add3DNodes(data);
            else _form.Add3DCells(data);
        }

        // A single geometry pick may resolve to thousands of mesh IDs. Reuse the original
        // picks without repeating hit tests or changing the selection used by the model.
        internal int[] GetPickedGeometryIds()
        {
            if (!_selection.IsGeometryBased()) return null;
            var picked = new HashSet<int>();
            foreach (SelectionNode node in _selection.Nodes)
            {
                int[] ids;
                if (node is SelectionNodeIds explicitIds) ids = explicitIds.ItemIds;
                else if (!_selection.TryGetNodeIds(node, out ids)) return null;
                if (ids == null) return null;
                ApplySelectionOperation(node, ids, picked);
            }
            return picked.Count == 0 ? null : picked.OrderBy(id => id).ToArray();
        }
    }

    public partial class FrmMain
    {
        // Ignore misses before the controller clears history or SelectionChanged resets the focused row.
        private static bool IgnoreEmptyRegionPick(bool pickerVisible, double[] point, double[][] planes)
        {
            return pickerVisible && point == null && planes == null;
        }

        internal void UpdateSelectionList(int[] ids)
        {
            if (_frmSelectItemSet == null) return;
            if (InvokeRequired)
            {
                InvokeIfRequired(() => UpdateSelectionList(ids));
                return;
            }
            if (!_frmSelectItemSet.Visible) return;
            _frmSelectItemSet.UpdateSelectionList(ids);
        }
    }

    public partial class FrmSelectItemSet
    {
        internal void UpdateSelectionList(int[] ids)
        {
            vtkSelectItem item = _controller.Selection.SelectItem;
            if (ids.Length > 0 && item is vtkSelectItem.Node or vtkSelectItem.Element or vtkSelectItem.Surface)
            {
                int[] geometryIds = _controller.GetPickedGeometryIds();
                if (geometryIds != null)
                {
                    item = vtkSelectItem.Geometry;
                    ids = geometryIds;
                }
            }
            ShowSelectionIds(item, ids);
            if (ids.Length == 0) QueueRestoredSelection();
        }

        // Editors can clear and then restore a saved selection while drawing their own highlights.
        private bool _restorePending;
        private void QueueRestoredSelection()
        {
            if (_restorePending || !IsHandleCreated) return;
            _restorePending = true;
            BeginInvoke(new Action(() =>
            {
                _restorePending = false;
                if (!Visible || _listedIds.Length != 0 || _controller.Selection.Nodes.Count == 0 ||
                    Controller.GetSelectionView(_controller.Selection) != _controller.CurrentView) return;
                int[] ids = _controller.GetSelectionIds();
                if (ids.Length > 0) UpdateSelectionList(ids);
            }));
        }

        private readonly Button _deleteRow = new Button { Name = "btnDeleteRow", Enabled = false };
        private bool _updatingRows;
        private readonly ListView _selectionList = new ListView();
        private int[] _listedIds = Array.Empty<int>();
        private vtkSelectItem _listedItem;

        private void InitializeSelectionList()
        {
            btnUndoSelection.Text = UiText.Get("Undo Selection");
            btnClearSelection.Text = UiText.Get("Delete All");
            label1.Text = UiText.Get("SHIFT - add\r\nCTRL - remove");
            _deleteRow.Text = UiText.Get("Delete");
            _deleteRow.Click += DeleteSelectedRow;
            Controls.Add(_deleteRow);
            _selectionList.MultiSelect = false;
            _selectionList.HideSelection = false;
            _selectionList.SelectedIndexChanged += PreviewSelectedRow;
            _selectionList.Name = "selectionList";
            _selectionList.View = View.Details;
            _selectionList.FullRowSelect = true;
            _selectionList.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            _selectionList.VirtualMode = true;
            _selectionList.Columns.Add(UiText.Get("Type"), LogicalToDeviceUnits(80));
            _selectionList.Columns.Add("ID", LogicalToDeviceUnits(100));
            _selectionList.RetrieveVirtualItem += (_, e) =>
            {
                int id = _listedIds[e.ItemIndex];
                e.Item = new ListViewItem(new[] { UiText.Get(SelectionTypeName(_listedItem, id)), id.ToString() });
            };
            Controls.Add(_selectionList);
        }

        private Size LayoutSelectionList()
        {
            // The compact dialog previously clipped these controls outside its right edge.
            gbFEMesh.Visible = btnSelectAll.Visible = btnInvertSelection.Visible = _expanded;
            int gap = gbGeometry.Left;
            int w = Math.Max((gbGeometry.Width - gap) / 2,
                new[] { btnUndoSelection, btnClearSelection, _deleteRow, btnMoreLess }
                    .Max(button => button.PreferredSize.Width));
            int h = Math.Max(btnUndoSelection.Height, btnUndoSelection.PreferredSize.Height);
            int x = gbGeometry.Left;
            int y = gbGeometry.Bottom + gap;
            btnUndoSelection.SetBounds(x, y, w, h);
            btnMoreLess.SetBounds(x + w + gap, y, w, h);
            _deleteRow.SetBounds(x, y + h + gap, w, h);
            btnClearSelection.SetBounds(x + w + gap, y + h + gap, w, h);
            label1.Location = new Point(x, btnClearSelection.Bottom + gap);
            int left = Math.Max(gbGeometry.Right, btnClearSelection.Right) + gap;
            if (_expanded)
            {
                gbFEMesh.Left = left;
                btnSelectAll.SetBounds(gbFEMesh.Right + gap, gbFEMesh.Top, w, h);
                btnInvertSelection.SetBounds(btnSelectAll.Left, btnSelectAll.Bottom + gap, w, h);
                left = btnSelectAll.Right + gap;
            }
            int bottom = Math.Max(label1.Bottom, gbFEMesh.Bottom);
            int width = LogicalToDeviceUnits(206);
            Size size = new Size(left + width + gap + Width - ClientSize.Width,
                            bottom + gap + Height - ClientSize.Height);
            _selectionList.SetBounds(left, gbGeometry.Top, width, bottom - gbGeometry.Top);
            return size;
        }

        internal void ShowSelectionIds(vtkSelectItem item, int[] ids)
        {
            _updatingRows = true;
            try
            {
                _deleteRow.Enabled = false;
                _selectionList.SelectedIndices.Clear();
                _listedItem = item;
                _listedIds = ids;
                _selectionList.VirtualListSize = ids.Length;
                _selectionList.Invalidate();
            }
            finally { _updatingRows = false; }
        }

        private void PreviewSelectedRow(object sender, EventArgs e)
        {
            if (_updatingRows) return;
            _deleteRow.Enabled = _selectionList.SelectedIndices.Count == 1;
            if (!Visible) return;
            try
            {
                int index = _deleteRow.Enabled ? _selectionList.SelectedIndices[0] : -1;
                _controller.PreviewSelectionRow(_listedItem, _listedIds, index);
            }
            catch (Exception ex) { ExceptionTools.Show(this, ex); }
        }

        private void DeleteSelectedRow(object sender, EventArgs e)
        {
            if (_selectionList.SelectedIndices.Count != 1) return;
            int id = _listedIds[_selectionList.SelectedIndices[0]];
            try { _controller.RemoveSelectionRow(_listedItem, id); }
            catch (Exception ex) { ExceptionTools.Show(this, ex); }
        }

        private static string SelectionTypeName(vtkSelectItem item, int id) => item switch
        {
            vtkSelectItem.Node => "Node",
            vtkSelectItem.Element => "Element",
            vtkSelectItem.Surface or vtkSelectItem.GeometrySurface => "Surface",
            vtkSelectItem.GeometryEdge => "Edge",
            vtkSelectItem.GeometryVertex => "Vertex",
            vtkSelectItem.Part => "Part",
            _ when FeMesh.IsPartGeometryId(id) => "Part",
            _ => (GeometryType)FeMesh.GetTypeIdFromGeometryId(id) switch
            {
                GeometryType.Vertex => "Vertex",
                GeometryType.Edge or GeometryType.ShellEdgeSurface => "Edge",
                GeometryType.ShellFrontSurface or
                GeometryType.ShellBackSurface or GeometryType.SolidSurface => "Surface",
                _ => "Geometry"
            }
        };
    }
}
