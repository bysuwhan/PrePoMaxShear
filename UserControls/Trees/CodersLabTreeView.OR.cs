using System.Drawing;
using System.Windows.Forms;

namespace UserControls
{
    public partial class CodersLabTreeView
    {
        internal void SetRegionWarning(TreeNode node, bool warning)
        {
            Color color = warning ? Color.Yellow : Color.Empty;
            int hash = node.GetHashCode();
            // Selection, hover and related-node highlights temporarily cover the base color.
            if (_relatedNodesOrigBackColor.ContainsKey(hash))
                _relatedNodesOrigBackColor[hash] = color;
            else if (htblSelectedNodesOrigColors.TryGetValue(hash, out Color[] saved))
                saved[0] = color;
            else if (node == _prevMouseOverNode && _prevMouseOverNodeColors != null)
                _prevMouseOverNodeColors[0] = color;
            else if (warning || node.BackColor == Color.Yellow)
                node.BackColor = color;
        }
    }
}
