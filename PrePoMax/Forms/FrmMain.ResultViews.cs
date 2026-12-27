using CaeGlobals;
using CaeJob;
using CaeMesh;
using CaeModel;
using CaeResults;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Forms;
using vtkControl;
using static CaeGlobals.UiText;

namespace PrePoMax
{
    public partial class FrmMain
    {
        private const string ViewsChunk = "result-views/v1";
        private ResultViewBook _book = new();
        private ResultView _activeView;
        private FeResults _viewSource;
        private ListBox _viewList;
        private bool _changingView;

        private void ConfigureResultViews()
        {
            var menu = new ContextMenuStrip();
            _viewList = new ListBox
            {
                ContextMenuStrip = menu, IntegralHeight = false, BorderStyle = BorderStyle.None,
                HorizontalScrollbar = true, Height = LogicalToDeviceUnits(26), DrawMode = DrawMode.OwnerDrawFixed
            };
            var section = new Panel
            {
                Name = "resultViewSection", BackColor = splitContainer1.BackColor
            };
            _viewList.AccessibleName = Get("Result views");
            _viewList.Dock = DockStyle.Top;
            _viewList.DrawItem += (_, e) =>
            {
                if (e.Index < 0 || e.Index >= _viewList.Items.Count) return;
                e.DrawBackground();
                var bounds = e.Bounds;
                bounds.Inflate(-_viewList.LogicalToDeviceUnits(5), 0);
                TextRenderer.DrawText(e.Graphics, _viewList.Items[e.Index].ToString(), e.Font, bounds, e.ForeColor,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                e.DrawFocusRectangle();
            };
            section.Controls.Add(_viewList);
            void FitSection()
            {
                section.Padding = new Padding(0, splitContainer1.SplitterWidth, 0, 0);
                section.Height = _viewList.Height + section.Padding.Top;
            }
            _viewList.SizeChanged += (_, _) => FitSection();
            section.DpiChangedAfterParent += (_, _) => FitSection();
            FitSection();
            _modelTree.AddResultViewSelector(section);
            _viewList.SelectedIndexChanged += (_, _) =>
            {
                if (_viewList.SelectedItem is ResultView target) SwitchResultView(target);
            };
            _viewList.MouseDown += (_, e) =>
            {
                if (e.Button != MouseButtons.Right) return;
                int row = _viewList.IndexFromPoint(e.Location);
                if (row >= 0) _viewList.SelectedIndex = row;
            };
            _viewList.Resize += (_, _) => SizeResultList();
            _viewList.FontChanged += (_, _) => SizeResultList();
            SizeResultList();
            menu.Items.Add(Get("Duplicate"), null, (_, _) => DuplicateResultView());
            menu.Items.Add(Get("Rename"), null, (_, _) => RenameResultView());
            var delete = menu.Items.Add(Get("Delete"), null, (_, _) => DeleteResultView());
            menu.Items.Add(new ToolStripSeparator());
            var time = new ToolStripMenuItem(Get("Synchronize time")) { CheckOnClick = true };
            menu.Items.Add(time);
            time.Click += (_, _) => { _book.SyncTime = time.Checked; _controller.ModelChanged = true; };
            menu.Opening += (_, e) =>
            {
                if (_activeView == null) { e.Cancel = true; return; }
                delete.Enabled = _book.Views.Count(_activeView.SameStep) > 1;
                time.Checked = _book.SyncTime;
            };
        }

        private void RefreshViewList()
        {
            if (_viewList == null) return;
            _viewList.BeginUpdate();
            _viewList.Items.Clear();
            _viewList.Enabled = _book.Views.Count > 0;
            foreach (var view in _book.Views) _viewList.Items.Add(view);
            _viewList.SelectedItem = _activeView;
            _viewList.EndUpdate();
            SizeResultList();
        }

        private void SizeResultList()
        {
            int rows = Math.Clamp(_viewList.Items.Count, 1, 5);
            _viewList.ItemHeight = _viewList.Font.Height + _viewList.LogicalToDeviceUnits(4);
            _viewList.HorizontalExtent = _book.Views.Select(v => TextRenderer.MeasureText(v.ToString(), _viewList.Font).Width
                + _viewList.LogicalToDeviceUnits(10)).DefaultIfEmpty().Max();
            _viewList.Height = rows * _viewList.ItemHeight +
                (_viewList.HorizontalExtent > _viewList.ClientSize.Width ? SystemInformation.HorizontalScrollBarHeight : 0);
        }

        private void DuplicateResultView()
        {
            CaptureResultView();
            var copy = _activeView.Copy();
            int i = 2;
            do copy.Suffix = _activeView.Suffix + " (" + i++ + ")";
            while (_book.Views.Any(v => v.SameStep(copy) && v.Suffix.Equals(copy.Suffix, StringComparison.OrdinalIgnoreCase)));
            _book.Views.Insert(_book.Views.FindLastIndex(copy.SameStep) + 1, copy);
            _activeView.LastInStep = false;
            copy.LastInStep = true;
            _activeView.Selected = false;
            _activeView = copy;
            _controller.ModelChanged = true;
            RefreshViewList();
        }

        private void RenameResultView()
        {
            using var dialog = new Form { Text = Get("Rename"), StartPosition = FormStartPosition.CenterParent,
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false };
            var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Padding = new Padding(10) };
            var input = new TextBox { Text = _activeView.Suffix, Width = LogicalToDeviceUnits(190) };
            var ok = new Button { Text = Get("OK"), DialogResult = DialogResult.OK };
            var cancel = new Button { Text = Get("Cancel"), DialogResult = DialogResult.Cancel };
            panel.Controls.AddRange(new Control[] { new Label { Text = _activeView.Step + "-", UseMnemonic = false,
                AutoSize = true, Anchor = AnchorStyles.Left }, input, ok, cancel });
            dialog.Controls.Add(panel);
            dialog.AcceptButton = ok;
            dialog.CancelButton = cancel;
            input.TextChanged += (_, _) => ok.Enabled = input.Text.Trim().Length > 0 &&
                !_book.Views.Any(v => v != _activeView && v.SameStep(_activeView) &&
                    v.Suffix.Equals(input.Text.Trim(), StringComparison.OrdinalIgnoreCase));
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            SetViewSuffix(input.Text.Trim());
        }

        private void SetViewSuffix(string suffix)
        {
            _activeView.Suffix = suffix;
            _controller.ModelChanged = true;
            RefreshViewList();
        }

        internal Dictionary<string, object> AutomateViews(string operation, string name, string file, string suffix, bool? sync)
        {
            return InvokeIfRequired(() =>
            {
                if (operation != "list")
                {
                    if (_activeView == null || _controller.CurrentView != ViewGeometryModelResults.Results)
                        throw new CaeException("Open a result and switch to the results tab first.");
                    if (operation == "rename" || suffix != null)
                    {
                        suffix = suffix?.Trim();
                        if (string.IsNullOrEmpty(suffix) || _book.Views.Any(v => v.SameStep(_activeView) &&
                            (operation == "duplicate" || v != _activeView) && v.Suffix.Equals(suffix, StringComparison.OrdinalIgnoreCase)))
                            throw new CaeException("Provide a unique, non-empty suffix for this step.");
                    }
                    switch (operation)
                    {
                        case "select":
                            var matches = _book.Views.Where(v => (file == null || v.File == file) &&
                                v.ToString().Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
                            if (matches.Length != 1) throw new CaeException("Specify a unique result view name and file.");
                            SwitchResultView(matches[0]);
                            if (_activeView != matches[0]) throw new CaeException("Could not select result view.");
                            break;
                        case "duplicate":
                            DuplicateResultView();
                            if (suffix != null) SetViewSuffix(suffix);
                            break;
                        case "rename": SetViewSuffix(suffix); break;
                        case "delete":
                            if (_book.Views.Count(_activeView.SameStep) < 2)
                                throw new CaeException("Keep at least one view per step.");
                            var removed = _activeView;
                            DeleteResultView();
                            if (_book.Views.Contains(removed)) throw new CaeException("Could not delete result view.");
                            break;
                        case "sync": _book.SyncTime = sync.Value; _controller.ModelChanged = true; break;
                        default: throw new ArgumentException(nameof(operation));
                    }
                }
                CaptureResultView();
                var views = new Dictionary<string, object>();
                foreach (var group in _book.Views.GroupBy(v => v.File))
                {
                    var items = new Dictionary<string, object>();
                    foreach (var v in group)
                        items[v.ToString()] = new Dictionary<string, object> {
                            ["step"] = v.Step, ["suffix"] = v.Suffix, ["field"] = v.Field,
                            ["component"] = v.Component, ["increment"] = v.Increment, ["time"] = v.Time
                        };
                    views[group.Key] = items;
                }
                return new Dictionary<string, object> {
                    ["active"] = _activeView?.ToString(), ["file"] = _activeView?.File,
                    ["sync_time"] = _book.SyncTime, ["views"] = views
                };
            });
        }

        private void DeleteResultView()
        {
            var removed = _activeView;
            var next = _book.Views.FirstOrDefault(v => v != removed && v.SameStep(removed));
            if (next == null) return;
            SwitchResultView(next);
            if (_activeView != next) return;
            _book.Views.Remove(removed);
            _controller.ModelChanged = true;
            RefreshViewList();
        }

        internal void RenameViewStep(string before, string after) => InvokeIfRequired(() =>
        {
            foreach (var view in _book.Views.Where(v => v.Step == before)) view.Step = after;
            RefreshViewList();
        });

        private Dictionary<string, PartDisplay> PartStates() =>
            _controller.CurrentResult.Mesh.Parts.Values.OfType<ResultPart>().ToDictionary(p => p.Name,
                p => new PartDisplay(p.Visible, p.Color.ToArgb(), p.ResultRepresentation));

        private ResultView DefaultView(string file, string step, int id)
        {
            var result = _controller.CurrentResult;
            return new ResultView { File = file, Step = step, StepId = id, Increment = -1,
                Job = SourceJob(result)?.Name, Radioss = result.Radioss != null,
                Parts = new(_book.Defaults[file]), Mode = ViewResultsTypeEnum.ColorContours,
                Edges = result.Radioss == null ? _controller.CurrentEdgesVisibility : vtkEdgesVisibility.NoEdges,
                Scale = result.Radioss == null ? DeformationScaleFactorTypeEnum.Automatic : DeformationScaleFactorTypeEnum.TrueScale,
                Factor = 1, Overlay = UndeformedModelTypeEnum.None };
        }

        private string[] ActiveStepNames(bool radioss) => _controller.Model.StepCollection.StepsList
            .Where(s => s.Active && s is not InitialStep && s is not BoundaryDisplacementStep && (!radioss || s is DynamicStep))
            .Select(s => s.Name).ToArray();

        internal void CaptureResultView() => InvokeIfRequired(() =>
        {
            var view = _activeView;
            var field = _controller.CurrentFieldData;
            if (_changingView || view == null || _controller.CurrentView != ViewGeometryModelResults.Results ||
                _controller.CurrentResult != _viewSource || field == null || view.StepId != field.StepId) return;
            view.Field = field.Name;
            view.Component = field.Component;
            view.Time = field.Time;
            view.Increment = field.StepIncrementId;
            view.Scale = GetDeformationType();
            view.Factor = GetDeformationFactor();
            view.Variable = tscbDeformationVariable.SelectedItem?.ToString();
            view.Parts = PartStates();
            _controller.CaptureDisplay(view);
        });

        private void SwitchResultView(ResultView target, int? increment = null)
        {
            if (_changingView || target == _activeView) return;
            try
            {
                CaptureResultView();
                if (target.SameStep(_activeView))
                {
                    if (_book.SyncTime) { target.Time = _activeView.Time; target.Increment = _activeView.Increment; }
                }
                if (target.File != _controller.AllResults.GetCurrentResultName())
                {
                    _changingView = true;
                    try { SetCurrentResults(target.File); }
                    finally { _changingView = false; }
                    if (_controller.AllResults.GetCurrentResultName() != target.File) return;
                }
                ApplyResultView(target, increment);
                _controller.ModelChanged = true;
            }
            catch (Exception ex) { ExceptionTools.Show(this, ex); }
            finally { RefreshViewList(); }
        }

        private FieldData ResolveViewField(ResultView view, int? increment)
        {
            var result = _controller.CurrentResult;
            int id = view.StepId;
            var fields = result.GetStepFieldNames(id);
            var visible = result.GetAllVisibleFiledNameComponentNames();
            var ids = result.GetStepIncrementIds(id);
            int desired = increment ?? (view.Increment < 0 ? ids.Last() :
                ids.OrderBy(i => Math.Abs(result.GetIncrementTime(id, i) - view.Time))
                   .ThenBy(i => i == view.Increment ? 0 : 1).First());
            foreach (string name in fields.OrderBy(n => n == view.Field ? 0 : 1))
            {
                if (!visible.TryGetValue(name, out var components)) continue;
                foreach (var component in components.OrderBy(c => c == view.Component ? 0 : 1))
                {
                    var data = result.GetFieldData(name, component, id, desired, true);
                    if (data.Valid) return data;
                }
            }
            return result.GetFirstComponentOfTheFirstFieldAtDefaultIncrement();
        }

        private void ApplyResultView(ResultView view, int? increment = null)
        {
            if (_changingView || view == null || _controller.CurrentView != ViewGeometryModelResults.Results) return;
            _changingView = true;
            bool render = RenderingOn;
            try
            {
                if (render) RenderingOn = false;
                if (_frmAnimation?.Visible == true) _frmAnimation.Hide();
                var field = ResolveViewField(view, increment);
                _viewSource = _controller.CurrentResult;
                foreach (var sibling in _book.Views.Where(v => v.File == view.File)) sibling.Selected = sibling == view;
                foreach (var sibling in _book.Views.Where(view.SameStep)) sibling.LastInStep = sibling == view;
                _activeView = view;
                ClearActiveTreeSelection();
                if (_controller.GetSectionViewPlane() != null) _controller.RemoveSectionView();
                foreach (var part in _viewSource.Mesh.Parts.Values.OfType<ResultPart>())
                {
                    if (!view.Parts.TryGetValue(part.Name, out var state) &&
                        !_book.Defaults[view.File].TryGetValue(part.Name, out state)) continue;
                    part.Visible = state.Visible;
                    part.Color = Color.FromArgb(state.Color);
                    part.ResultRepresentation = state.Contours;
                }
                _controller.RestoreDisplay(view, field);
                SetStepAndIncrementIds(field.StepId, field.StepIncrementId);
                if (tscbDeformationVariable.Items.Count > 0)
                    tscbDeformationVariable.SelectedIndex = Math.Max(0, tscbDeformationVariable.Items.IndexOf(view.Variable ?? ""));
                SetDeformationFactor(view.Factor);
                SetDeformationType(view.Scale);
                RegenerateTree();
                SelectFieldOutputComponent(field.Name, field.Component);
                _controller.CurrentFieldData = field;
                _controller.ViewResultsType = view.Mode;
                SetCurrentEdgesVisibilities(view.Edges);
                UpdateComplexControlStates();
                UpdateResultsTypeIconStates();
                RefreshViewList();
            }
            finally
            {
                if (render) RenderingOn = true;
                _changingView = false;
            }
        }

        internal void BindResultViews(int? requestedIncrement = null) => InvokeIfRequired(() =>
        {
            if (_changingView || _controller.AllResults == null) return;
            var all = _controller.AllResults;
            _book.Views.RemoveAll(v => !all.ContainsResult(v.File));
            foreach (var key in _book.Defaults.Keys.Where(k => !all.ContainsResult(k)).ToArray())
                _book.Defaults.Remove(key);
            var result = _controller.CurrentResult;
            var file = all.GetCurrentResultName();
            if (file == null || result?.Mesh == null || !result.HasFieldComponents())
            {
                _activeView = null;
                _viewSource = null;
                RefreshViewList();
                return;
            }
            var steps = result.GetAllStepIds();
            var names = ActiveStepNames(result.Radioss != null);
            if (!_book.Defaults.ContainsKey(file)) _book.Defaults[file] = PartStates();
            var defaults = _book.Defaults[file];
            var parts = PartStates();
            foreach (var key in defaults.Keys.Except(parts.Keys).ToArray())
            {
                defaults.Remove(key);
                foreach (var view in _book.Views.Where(v => v.File == file)) view.Parts.Remove(key);
            }
            foreach (var pair in parts) defaults.TryAdd(pair.Key, pair.Value);
            _book.Views.RemoveAll(v => v.File == file && !steps.Contains(v.StepId));
            foreach (int id in steps)
            {
                if (_book.Views.Any(v => v.File == file && v.StepId == id)) continue;
                var step = id > 0 && id <= names.Length ? names[id - 1] : "Step-" + id;
                _book.Views.Add(DefaultView(file, step, id));
            }
            var group = _book.Views.Where(v => v.File == file).ToArray();
            var target = group.FirstOrDefault(v => v.Selected) ??
                group.FirstOrDefault(v => v.StepId == _controller.CurrentFieldData?.StepId) ?? group.FirstOrDefault();
            if (target == null) return;
            if (target.Field == null && _controller.CurrentFieldData?.StepId == target.StepId)
            {
                requestedIncrement ??= _controller.CurrentFieldData.StepIncrementId;
                target.Field = _controller.CurrentFieldData.Name;
                target.Component = _controller.CurrentFieldData.Component;
            }
            ApplyResultView(target, requestedIncrement);
            _controller.CheckProjectMode();
        });

        private void FollowResultStep(int id, int increment)
        {
            if (_changingView || _activeView == null || _activeView.StepId == id) return;
            var next = _book.Views.Where(v => v.File == _activeView.File && v.StepId == id)
                .OrderByDescending(v => v.LastInStep).FirstOrDefault();
            if (next != null) SwitchResultView(next, increment);
        }

        internal void SaveResultViews(PmxContainer container, int level) => InvokeIfRequired(() =>
        {
            CaptureResultView();
            if (_book.Views.Count > 0)
                container.Add(ViewsChunk, JsonSerializer.SerializeToUtf8Bytes(_book, ResultViewBook.Options), level);
        });

        internal void ReadResultViews(PmxContainer container) => InvokeIfRequired(() =>
        {
            ClearResultViews();
            if (!container.TryGetChunk(ViewsChunk, out var chunk) || !chunk.IsIntact()) return;
            try
            {
                var book = JsonSerializer.Deserialize<ResultViewBook>(chunk.GetRawBytes(), ResultViewBook.Options);
                if (book?.Views != null && book.Defaults != null) _book = book;
            }
            catch (JsonException ex) { WriteDataToOutput(ex.Message); }
        });

        private void ClearResultViews()
        {
            _activeView = null;
            _viewSource = null;
            _book = new();
            RefreshViewList();
        }

        private AnalysisJob SourceJob(FeResults result)
        {
            if (result?.FileName == null) return null;
            return _controller.GetAllJobs().FirstOrDefault(job => result.Radioss != null
                ? job.FEMSolver == FEMSolverEnum.OpenRadioss &&
                  string.Equals(Path.GetDirectoryName(result.FileName), job.RadiossDirectory, StringComparison.OrdinalIgnoreCase) &&
                  Path.GetFileName(result.FileName).StartsWith(job.Name + "A", StringComparison.OrdinalIgnoreCase)
                : job.FEMSolver != FEMSolverEnum.OpenRadioss && job.WorkDirectory != null &&
                  string.Equals(Path.Combine(job.WorkDirectory, job.ResultsFileName), result.FileName, StringComparison.OrdinalIgnoreCase));
        }

        // Keep the result collection key stable across new run directories and step renames.
        private string ExistingJobKey(AnalysisJob job)
        {
            bool radioss = job.FEMSolver == FEMSolverEnum.OpenRadioss;
            string step = radioss ? ActiveStepNames(true).FirstOrDefault() ?? "Step-1" : null;
            return _book.Views.FirstOrDefault(v => v.Job == job.Name && v.Radioss == radioss &&
                (!radioss || v.Step == step))?.File;
        }

        internal string ResultKey(FeResults result) => InvokeIfRequired(() =>
        {
            var job = SourceJob(result);
            return job == null ? result.FileName : ExistingJobKey(job) ?? result.FileName;
        });

        private void RefreshSolvedViews(string name)
        {
            if (_book.Views.Count == 0 || IsStateOpening() || IsStateRegeneratingOrUndoing() || _controller.BatchRegenerationMode) return;
            var job = _controller.GetAllJobs().FirstOrDefault(j => j.Name == name);
            if (job == null || job.JobStatus != JobStatus.OK || job.OnlyCheckModel) return;
            if (ExistingJobKey(job) != null) OpenAnalysisResults(name);
        }
    }
}
