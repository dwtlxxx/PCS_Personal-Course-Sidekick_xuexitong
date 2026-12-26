using System;
using System.Drawing;
using System.Windows.Forms;

namespace Pcs {
 // 5.25.0：响应式重排 —— 两列布局在宽度不够时变成上下堆叠（单列），宽度够了两列恢复。
 public static class Reflow {
  public static void TwoColumns(TableLayoutPanel body, Control colA, Control colB, float pctA, float pctB, int threshold, Action<bool> onToggle) {
   bool stacked = false;
   body.Resize += delegate {
    try {
     bool want = body.ClientSize.Width > 0 && body.ClientSize.Width < threshold;
     if (want == stacked) return;
     body.SuspendLayout();
     stacked = want;
     if (stacked) {
      body.ColumnCount = 1; body.RowCount = 2;
      body.ColumnStyles.Clear(); body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
      body.RowStyles.Clear();
      body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
      body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
      body.SetCellPosition(colA, new TableLayoutPanelCellPosition(0, 0));
      body.SetCellPosition(colB, new TableLayoutPanelCellPosition(0, 1));
      colA.Margin = new Padding(0, 0, 0, AppTheme.S16);
      colB.Margin = new Padding(0);
     } else {
      body.ColumnCount = 2; body.RowCount = 1;
      body.ColumnStyles.Clear();
      body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, pctA));
      body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, pctB));
      body.RowStyles.Clear();
      body.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
      body.SetCellPosition(colA, new TableLayoutPanelCellPosition(0, 0));
      body.SetCellPosition(colB, new TableLayoutPanelCellPosition(1, 0));
      colA.Margin = new Padding(0, 0, AppTheme.S16, 0);
      colB.Margin = new Padding(0);
     }
     if (onToggle != null) onToggle(stacked);
     body.ResumeLayout(true);
    } catch (Exception) { try { body.ResumeLayout(true); } catch (Exception) { } }
   };
  }
 }
}
