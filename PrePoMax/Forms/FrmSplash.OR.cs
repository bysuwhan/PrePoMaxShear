// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace PrePoMax.Forms
{
    public partial class FrmSplash
    {
        private static void OpenProject(string url)
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }

        private readonly Panel _forkHeader = new Panel();

        private void InitializeForkControls()
        {
            // Keep the entire upstream splash in its own coordinate system, including its background.
            var original = new Panel
            {
                Name = "originalSplash",
                Dock = DockStyle.Fill,
                BackgroundImage = BackgroundImage,
                BackgroundImageLayout = BackgroundImageLayout,
                BackColor = BackColor
            };
            BackgroundImage = null;
            var children = new Control[Controls.Count];
            Controls.CopyTo(children, 0);
            original.Controls.AddRange(children);

            SizeF scale = GetScaleFactor();
            int X(int x) => (int)System.Math.Round(x * scale.Width);
            int Y(int y) => (int)System.Math.Round(y * scale.Height);
            _forkHeader.Name = "forkHeader";
            _forkHeader.Dock = DockStyle.Top;
            int headerHeight = labProgramName.Height + Y(30);
            var gap = new Panel { Name = "forkGap", Dock = DockStyle.Bottom, Height = Y(6), BackColor = Color.White };
            _forkHeader.Height = headerHeight + gap.Height;
            // Match the solid blue strip in the selected upstream splash image.
            _forkHeader.BackColor = ((Bitmap)original.BackgroundImage).GetPixel(10, 10);
            var title = new Label
            {
                Name = "labForkTitle",
                Text = Globals.ForkTitle,
                ForeColor = Color.Black,
                Font = labProgramName.Font,
                Bounds = new Rectangle(X(11), Y(2), X(575), labProgramName.Height),
                TextAlign = ContentAlignment.MiddleLeft
            };
            var subtitle = new Label
            {
                Name = "labForkSubtitle",
                Text = "Unofficial fork of PrePoMax",
                ForeColor = Color.FromArgb(18, 36, 57),
                Font = new Font("Segoe UI", 9.75F),
                Bounds = new Rectangle(X(14), title.Bottom, X(244), Y(22)),
                TextAlign = ContentAlignment.MiddleLeft
            };
            var repository = new LinkLabel
            {
                Name = "llRepository",
                Text = Globals.ForkRepository,
                Font = subtitle.Font,
                LinkColor = Color.FromArgb(8, 32, 70),
                ActiveLinkColor = Color.Black,
                Bounds = new Rectangle(X(260), subtitle.Top, X(326), subtitle.Height),
                TextAlign = ContentAlignment.MiddleRight,
                TabIndex = 13
            };
            repository.LinkClicked += (_, _) => OpenProject(Globals.ForkRepository);
            _forkHeader.Controls.AddRange([title, subtitle, repository, gap]);
            Controls.Add(original);
            Controls.Add(_forkHeader);
        }
    }
}
