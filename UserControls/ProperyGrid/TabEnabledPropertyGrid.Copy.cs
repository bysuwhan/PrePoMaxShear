using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UserControls
{
    public partial class TabEnabledPropertyGrid
    {
        // Keep the native help pane responsible for sizing, localization and splitter drags.
        private void EnableHelpSelection()
        {
            Control pane = Controls.Cast<Control>().FirstOrDefault(c => c.GetType().Name == "HelpPane");
            if (pane == null) return;
            foreach (Label label in pane.Controls.OfType<Label>())
            {
                var text = new TextBox
                {
                    Dock = DockStyle.Fill,
                    Multiline = true,
                    ReadOnly = true,
                    TabStop = false,
                    BorderStyle = BorderStyle.None,
                    BackColor = label.BackColor,
                    Text = label.Text.TrimStart('\u200B'),
                    AccessibleName = label.AccessibleName
                };
                label.TextChanged += (_, _) => text.Text = label.Text.TrimStart('\u200B');
                label.BackColorChanged += (_, _) => text.BackColor = label.BackColor;
                label.Controls.Add(text);
            }
        }

        private bool CopyGridSelection()
        {
            Control view = GetGridView();
            if (!view.ContainsFocus || SelectedGridItem is not GridItem item) return false;
            TextBox editor = view.Controls.OfType<TextBox>().FirstOrDefault(t => t.Visible);
            if (editor is { Focused: true, SelectionLength: > 0 }) return false;
            if (editor is { PasswordChar: not '\0' } || editor?.UseSystemPasswordChar == true) return true;

            // Use the editor's formatted text, including translated choices and units.
            string text = item.Label.TrimStart('\u200B');
            if (item.GridItemType != GridItemType.Category && editor != null)
                text += ": " + editor.Text;
            if (text.Length == 0) return false;
            try { Clipboard.SetText(text); }
            catch (ExternalException) { System.Media.SystemSounds.Beep.Play(); }
            return true;
        }
    }
}
