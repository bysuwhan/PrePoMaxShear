using CaeGlobals;
using CaeResults;
using CaeJob;
using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using static CaeGlobals.UiText;

namespace PrePoMax
{
    public partial class FrmMain
    {
        private ToolStripMenuItem _radiossResults;

        internal void EnableRadiossPlayback(bool enabled)
        {
            _vtk.DynamicFrameRenderer = enabled ? DrawRadiossFrame : null;
        }

        private void DrawRadiossFrame(double position)
        {
            var results = _controller.CurrentResult;
            if (results?.Radioss == null) return;
            int increment = Math.Clamp((int)Math.Round(position) + 1, 1, results.Radioss.Count);
            var field = _controller.CurrentFieldData;
            _controller.CurrentFieldData = results.GetFieldData(field.Name, field.Component, 1, increment, true);
            SetStepAndIncrementIds(1, increment);
            _controller.DrawResults(false);
        }

        private void ConfigureRadiossResults()
        {
            _radiossResults = new ToolStripMenuItem(Get("Open OpenRadioss results…"), null, (_, _) =>
            {
                using var dialog = new OpenFileDialog
                {
                    Title = Get("Select an OpenRadioss animation frame"),
                    Filter = "OpenRadioss (A001, A002, …)|*A???;*A????;*A?????|*.*|*.*"
                };
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                var match = Regex.Match(Path.GetFileName(dialog.FileName), @"^(.+)A([0-9]{3,})$", RegexOptions.IgnoreCase);
                if (!match.Success) { MessageBoxes.ShowError(Get("Select an OpenRadioss animation frame")); return; }
                ShowRadiossAnimation(Path.GetDirectoryName(dialog.FileName), match.Groups[1].Value, dialog.FileName);
            });
            tsmiResults.DropDownItems.Insert(0, _radiossResults);
        }

        private async void ShowRadiossAnimation(string folder, string job, string selected = null)
        {
            try { await LoadRadiossFrames(folder, job, selected, false); }
            catch (Exception ex) { ExceptionTools.Show(this, ex); }
        }

        internal void OpenRadiossFrames(string file, AnalysisJob analysis)
        {
            string name = analysis?.Name ?? Regex.Match(Path.GetFileName(file), @"^(.+)[Aa][0-9]{3,}$").Groups[1].Value;
            string folder = analysis?.RadiossDirectory ?? Path.GetDirectoryName(file);
            if (string.IsNullOrEmpty(name) || !Directory.Exists(folder))
                throw new CaeException(Get("No OpenRadioss animation frames found."));
            // Python must see the loaded result before its next statement and receive any load error.
            LoadRadiossFrames(folder, name, file, true).GetAwaiter().GetResult();
        }

        private async System.Threading.Tasks.Task LoadRadiossFrames(string folder, string job, string selected, bool synchronous)
        {
            string[] files = RadiossAnimation.Files(folder, job);
            if (files.Length == 0) throw new CaeException(Get("No OpenRadioss animation frames found.") + Environment.NewLine + folder);
            int index = selected == null ? files.Length - 1 :
                Array.FindIndex(files, f => string.Equals(f, selected, StringComparison.OrdinalIgnoreCase));
            bool fitOnOpen = _controller.CurrentResult == null || selected != null;
            void Read(string path, string parameters)
            {
                var results = FeResults.ReadRadioss(files, _controller.Model?.UnitSystem);
                if (results.Radioss.HistoryWarning != null) WriteDataToOutput(results.Radioss.HistoryWarning);
                _controller.SetResults(results);
                _controller.CurrentEdgesVisibility = vtkControl.vtkEdgesVisibility.NoEdges;
                var data = results.GetFirstComponentOfTheFirstFieldAtDefaultIncrement();
                _controller.CurrentFieldData = results.GetFieldData(data.Name, data.Component, 1, Math.Max(0, index) + 1);
                InvokeIfRequired(() =>
                {
                    tscbDeformationVariable.SelectedIndex = 0;
                    SetDeformationType(DeformationScaleFactorTypeEnum.TrueScale);
                });
            }
            void Finish()
            {
                if (_frmMonitor?.Visible == true) CloseMonitorWindow();
                if (selected != null) BindResultViews(index + 1);
                if (fitOnOpen)
                {
                    SetStandardView("Isometric", false);
                    SetZoomToFit(false);
                }
                ArrangeVisibleArrowWidgets();
            }
            if (synchronous)
            {
                Open(files[0], Read, false);
                InvokeIfRequired(Finish);
            }
            else await OpenAsync(files[0], Read, false, Finish);
        }
    }
}
