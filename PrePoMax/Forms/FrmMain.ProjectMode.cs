using CaeGlobals;
using System;
using System.Linq;
using System.Windows.Forms;
using static CaeGlobals.UiText;

namespace PrePoMax
{
    public partial class FrmMain
    {
        private ToolStripStatusLabel _modeLabel;
        private ToolStripMenuItem _pmxItem, _pmxshItem;

        private void ConfigureProjectMode()
        {
            _modeLabel = new ToolStripStatusLabel
            {
                Name = "tsslProjectMode", Margin = tsslUnitSystem.Margin,
                BorderSides = ToolStripStatusLabelBorderSides.Left,
                BorderStyle = Border3DStyle.Etched, Padding = new Padding(6, 0, 2, 0)
            };
            statusStripMain.Items.Insert(statusStripMain.Items.IndexOf(tsslUnitSystem) + 1, _modeLabel);
            var menu = new ToolStripMenuItem(Get("Mode")) { Name = "tsmiProjectMode" };
            _pmxItem = new ToolStripMenuItem("PMX", null, (_, _) => ChooseMode("PMX"));
            _pmxshItem = new ToolStripMenuItem("PMXSH", null, (_, _) => ChooseMode("PMXSH"));
            menu.DropDownItems.AddRange(new ToolStripItem[] { _pmxItem, _pmxshItem });
            tsmiFile.DropDownItems.Insert(tsmiFile.DropDownItems.IndexOf(tsmiSaveAs) + 1, menu);
            DisplayProjectMode(false);
        }

        internal void DisplayProjectMode(bool fork)
        {
            if (_modeLabel == null) return;
            InvokeIfRequired(() =>
            {
                _modeLabel.Text = fork ? "Mode: PMXSH" : "Mode: PMX";
                _pmxItem.Checked = !fork;
                _pmxshItem.Checked = fork;
            });
        }

        internal void WarnProjectMode()
        {
            if (_cmdOptions.ShowGui == "Yes")
                MessageBoxes.ShowWarning(Get("This feature is incompatible with the original PrePoMax. The file will be saved with the '.pmxsh' extension."));
        }

        internal string[] ResultViewBlockers() => InvokeIfRequired(() =>
        {
            var files = _controller.AllResults.GetResultNames();
            var views = files.SelectMany(file => _book.Views.Where(v => v.File == file)
                .Select(v => file + " / " + v).DefaultIfEmpty(file)).ToArray();
            return views.Length <= 1 ? Array.Empty<string>() :
                views.Select(name => Get("Result views") + " · " + name).ToArray();
        });

        private void ChooseMode(string mode)
        {
            try { _controller.ChangeProjectMode(mode); }
            catch (CaeException ex)
            {
                using var dialog = new Form { Text = Get("Mode"), StartPosition = FormStartPosition.CenterParent,
                    Width = LogicalToDeviceUnits(480), Height = LogicalToDeviceUnits(300),
                    MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, Padding = new Padding(10) };
                var text = new TextBox { ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Both,
                    WordWrap = false, Text = ex.Message, Dock = DockStyle.Fill };
                var ok = new Button { Text = Get("OK"), DialogResult = DialogResult.OK, AutoSize = true };
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
                buttons.Controls.Add(ok);
                dialog.Controls.Add(text);
                dialog.Controls.Add(buttons);
                dialog.AcceptButton = dialog.CancelButton = ok;
                dialog.ShowDialog(this);
            }
        }
    }
}
