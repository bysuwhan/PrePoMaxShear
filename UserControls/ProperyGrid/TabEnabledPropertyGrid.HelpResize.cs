using System;
using System.Reflection;
using System.Windows.Forms;

namespace UserControls
{
    public partial class TabEnabledPropertyGrid
    {
        // Reuse the WinForms hit test and layout, bypassing only the XOR drag preview.
        private const BindingFlags DividerFlags = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly MethodInfo DividerHit = typeof(PropertyGrid).GetMethod("DividerInside", DividerFlags);
        private static readonly MethodInfo DividerLimit = typeof(PropertyGrid).GetMethod("DividerLimitMove", DividerFlags);
        private static readonly MethodInfo DividerLayout = typeof(PropertyGrid).GetMethod("OnLayoutInternal", DividerFlags);
        private static readonly PropertyInfo PaneUserSized = DividerHit?.ReturnType.GetProperty("UserSized",
            DividerFlags | BindingFlags.Public);
        private Control _dragHelp;
        private int _grabOffset;

        protected override void OnMouseDown(MouseEventArgs e)
        {
            // Fall back to native dragging if the framework changes its internal pane API.
            if (e.Button == MouseButtons.Left && DividerLayout != null && DividerLimit != null &&
                PaneUserSized?.CanWrite == true && DividerHit.Invoke(this, [e.Y]) is Control pane &&
                pane.GetType().Name == "HelpPane")
            {
                Capture = true;
                _dragHelp = pane;
                _grabOffset = pane.Top - e.Y;
                Cursor = Cursors.HSplit;
                return;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_dragHelp == null) base.OnMouseMove(e);
            else ResizeHelp(e.Y);
        }

        private void ResizeHelp(int y)
        {
            Control pane = _dragHelp;
            int top = (int)DividerLimit.Invoke(this, [pane, y + _grabOffset]);
            int height = pane.Bottom - top;
            if (height <= 0 || height == pane.Height) return;
            PaneUserSized.SetValue(pane, true);
            pane.Height = height;
            DividerLayout.Invoke(this, [true]);
            Update();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_dragHelp == null || e.Button != MouseButtons.Left)
            {
                base.OnMouseUp(e);
                return;
            }
            try { ResizeHelp(e.Y); }
            finally { Capture = false; }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture && _dragHelp != null)
            {
                _dragHelp = null;
                Cursor = null;
            }
            base.OnMouseCaptureChanged(e);
        }
    }
}
