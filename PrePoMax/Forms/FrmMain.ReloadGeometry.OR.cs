using CaeGlobals;
using System;
using System.Threading.Tasks;
using System.Windows.Forms;
using UserControls;

namespace PrePoMax
{
    public partial class FrmMain
    {
        private ToolStripMenuItem _reloadGeometry;

        private void InitializeReloadGeometryMenu()
        {
            if (_reloadGeometry != null) return;
            var items = tsmiImportFile.Owner.Items;
            _reloadGeometry = new ToolStripMenuItem("Reload Geometry...", null, ReloadGeometryClick);
            items.Insert(items.IndexOf(tsmiImportFile) + 1, _reloadGeometry);
        }

        private async void ReloadGeometryClick(object sender, EventArgs e)
        {
            if (IsBusyForUserInput()) return;
            using var dialog = new OpenFileDialog
            {
                Title = UiText.Get("Reload Geometry..."),
                Filter = "STEP, STL (*.stp, *.step, *.stl)|*.stp;*.step;*.stl"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            if (!SetStateWorking(Globals.ImportingText)) return;
            try
            {
                if (!await Task.Run(() => _controller.ReloadGeometryCommand(dialog.FileName, review: true))) return;
                MessageBox.Show(this, UiText.Get("Remesh the replaced parts. Review yellow items in the model tree before solving."),
                                dialog.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { ExceptionTools.Show(this, ex); }
            finally { SetStateReady(Globals.ImportingText); }
        }
    }
}
