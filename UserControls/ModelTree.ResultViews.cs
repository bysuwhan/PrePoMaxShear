using System.Windows.Forms;

namespace UserControls
{
    public partial class ModelTree
    {
        public void AddResultViewSelector(Control selector)
        {
            tpResults.SuspendLayout();
            stbResults.Dock = DockStyle.Top;
            selector.Dock = DockStyle.Bottom;
            cltvResults.Dock = DockStyle.Fill;
            stbResults.EnabledChanged += (_, _) => selector.Enabled = stbResults.Enabled;
            tpResults.Controls.Add(selector);
            selector.BringToFront();
            cltvResults.BringToFront();
            tpResults.ResumeLayout();
        }
    }
}
