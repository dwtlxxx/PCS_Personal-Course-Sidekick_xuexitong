using System;
using System.Drawing;
using System.Windows.Forms;

namespace Pcs {
 public sealed class WorkshopView : UserControl {
  readonly WorkshopViewModel vm;
  readonly ListBox steps;
  readonly TextBox name;
  readonly TextBox url;
  readonly SelectBox saveMode;
  readonly Label state;
  readonly LogView record;
  readonly Label stepsEmpty;

  public WorkshopView(WorkshopViewModel vm) {
   this.vm = vm;
   AppTheme.ApplyPage(this);
   Font = AppTheme.Body;

   var header = new PageHeader("任务工坊", "把一次刷课拆成步骤：添加 → 示范 → 保存");
   var demo = Skin.Primary("示范一次");
   var save = Skin.Ghost("保存草稿");
   var importTop = Skin.Ghost("导入任务包");
   var exportTop = Skin.Ghost("导出任务包");
   header.Actions.Controls.Add(importTop);
   header.Actions.Controls.Add(exportTop);
   header.Actions.Controls.Add(demo);
   header.Actions.Controls.Add(save);

   // ---------- 左：步骤清单 ----------
   var stepsCard = Skin.Card("步骤清单", "从上到下依次执行；选中一行可改名、删除、调整顺序");
   stepsCard.Margin = new Padding(0, 0, 0, AppTheme.S16);
   var stepsGrid = new TableLayoutPanel();
   stepsGrid.Dock = DockStyle.Fill; stepsGrid.ColumnCount = 1; stepsGrid.RowCount = 3;
   stepsGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   stepsGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   stepsGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

   steps = Skin.PlainList();
   steps.Font = AppTheme.Body;
   var listWrap = new Panel();
   listWrap.Dock = DockStyle.Fill; listWrap.BackColor = AppTheme.Surface;
   listWrap.Controls.Add(steps);
   stepsEmpty = new Label();
   stepsEmpty.Dock = DockStyle.Fill; stepsEmpty.TextAlign = ContentAlignment.MiddleCenter;
   stepsEmpty.Font = AppTheme.Small; stepsEmpty.ForeColor = AppTheme.TextTertiary;
   stepsEmpty.BackColor = AppTheme.Surface;
   stepsEmpty.Text = "还没有步骤。\n点下方「添加」，或右上角「示范一次」让程序自动写一条。";
   listWrap.Controls.Add(stepsEmpty);
   stepsEmpty.BringToFront();

   var bar = new FlowLayoutPanel();
   bar.Dock = DockStyle.Top; bar.AutoSize = true; bar.WrapContents = true; bar.Margin = new Padding(0, AppTheme.S12, 0, 0);   // 5.22.0：Dock=Fill+AutoSize 会撑出列宽
   var add = Skin.Ghost("添加");
   var rename = Skin.Ghost("改名");
   var del = Skin.Ghost("删除");
   var up = Skin.Ghost("上移");
   var down = Skin.Ghost("下移");
   bar.Controls.Add(add); bar.Controls.Add(rename); bar.Controls.Add(del); bar.Controls.Add(up); bar.Controls.Add(down);
   // 5.29.0：5 个按钮每个最小 88 宽 → 480 > 列宽 408 → 「下移」掉第二行。改小最小宽（文字还是自适应）
   foreach (Button bb in new Button[] { add, rename, del, up, down }) { bb.MinimumSize = new Size(AppTheme.Px(60), AppTheme.ButtonHeight); bb.Padding = new Padding(AppTheme.Px(8), AppTheme.Px(2), AppTheme.Px(8), AppTheme.Px(2)); bb.Margin = new Padding(0, 0, AppTheme.S4, AppTheme.S4); }

   state = new Label();
   state.AutoSize = false; state.Dock = DockStyle.Fill; state.Height = AppTheme.Px(24);
   state.Font = AppTheme.Small; state.ForeColor = AppTheme.TextTertiary;
   state.TextAlign = ContentAlignment.MiddleLeft; state.AutoEllipsis = true;
   state.Margin = new Padding(0, AppTheme.S6, 0, 0);

   stepsGrid.Controls.Add(listWrap, 0, 0);
   stepsGrid.Controls.Add(bar, 0, 1);
   stepsGrid.Controls.Add(state, 0, 2);
   stepsCard.Body.Controls.Add(stepsGrid);

   // ---------- 右：任务信息 + 示范记录 ----------
   var infoCard = Skin.Card("任务信息", "任务名与网址会写进草稿，导入时一起恢复");
   infoCard.UseAutoHeight();
   infoCard.Margin = new Padding(0, 0, 0, AppTheme.S16);
   var fields = Skin.Params(128);
   name = Skin.Input(vm.TaskName);
   name.TextChanged += delegate { vm.TaskName = name.Text; };
   Skin.AddRow(fields, "任务名", Skin.InputShell(name, AppTheme.ControlHeight), "");
   url = Skin.Input(vm.Url);
   url.TextChanged += delegate { vm.Url = url.Text; };
   Skin.AddRow(fields, "课程网址", Skin.InputShell(url, AppTheme.ControlHeight), "");
   saveMode = Skin.Combo(vm.SaveModeList);
   saveMode.SelectedIndex = Math.Max(0, Array.IndexOf(vm.SaveModeList, vm.SaveMode));
   saveMode.SelectedIndexChanged += delegate { vm.SetSaveMode(saveMode.Text); };
   Skin.AddRow(fields, "保存内容", saveMode, "");
   infoCard.Body.Controls.Add(fields);

   var recordCard = Skin.Card("示范与保存记录", "示范完成后会自动写成一条步骤");
   record = Skin.LogBox("还没有记录。点右上角「示范一次」跟着 5 步走完，这里会显示结果。");
   recordCard.Body.Controls.Add(record);

   var tipsCard = Skin.Card("怎么做", "第一次用按这个顺序");
   tipsCard.UseAutoHeight();
   var tips = new TableLayoutPanel(); tips.Dock = DockStyle.Top; tips.AutoSize = true; tips.ColumnCount = 1;
   tips.Controls.Add(Skin.Hint("① 「添加」写一个动作，或「示范一次」记录真实点击位置。"), 0, 0);
   tips.Controls.Add(Skin.Hint("② 「保存草稿」存到本机；「导出」可发给别人。"), 0, 1);
   tips.Controls.Add(Skin.Hint("③ 运行时按顺序执行，用锚点图核对位置。"), 0, 2);
   tipsCard.Body.Controls.Add(tips);
   tipsCard.Margin = new Padding(0, 0, 0, AppTheme.S16);

   var rightCol = new TableLayoutPanel();
   rightCol.Dock = DockStyle.Fill; rightCol.ColumnCount = 1; rightCol.RowCount = 3;
   rightCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   rightCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   rightCol.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   rightCol.Margin = new Padding(0);
   infoCard.Margin = new Padding(0, 0, 0, AppTheme.S16);
   recordCard.Margin = new Padding(0, 0, 0, AppTheme.S16);
   rightCol.Controls.Add(infoCard, 0, 0);
   rightCol.Controls.Add(tipsCard, 0, 1);
   rightCol.Controls.Add(recordCard, 0, 2);

   var body = new TableLayoutPanel();
   body.Dock = DockStyle.Fill; body.ColumnCount = 2; body.RowCount = 1;
   body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48f));
   body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52f));
   body.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   var leftCol = new TableLayoutPanel();
   leftCol.Dock = DockStyle.Fill; leftCol.ColumnCount = 1; leftCol.RowCount = 2;
   leftCol.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   leftCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   leftCol.Margin = new Padding(0, 0, AppTheme.S16, 0);
   leftCol.Controls.Add(stepsCard, 0, 0);
   body.Controls.Add(leftCol, 0, 0);
   body.Controls.Add(rightCol, 1, 0);
   // 5.25.0：窄 → 单列（步骤清单吃掉 260 高；示范记录吃掉 220 高）
   Reflow.TwoColumns(body, leftCol, rightCol, 48f, 52f, AppTheme.Px(900), delegate(bool st) {
    if (st) {
     leftCol.Dock = DockStyle.Top; leftCol.AutoSize = true; leftCol.AutoSizeMode = AutoSizeMode.GrowAndShrink;
     if (leftCol.RowStyles.Count > 0) leftCol.RowStyles[0] = new RowStyle(SizeType.Absolute, AppTheme.Px(260));
     rightCol.Dock = DockStyle.Top; rightCol.AutoSize = true; rightCol.AutoSizeMode = AutoSizeMode.GrowAndShrink;
     if (rightCol.RowStyles.Count > 2) rightCol.RowStyles[2] = new RowStyle(SizeType.Absolute, AppTheme.Px(220));
    } else {
     rightCol.AutoSize = false; rightCol.Dock = DockStyle.Fill;
     if (rightCol.RowStyles.Count > 2) rightCol.RowStyles[2] = new RowStyle(SizeType.Percent, 100f);
     leftCol.AutoSize = false; leftCol.Dock = DockStyle.Fill;
     if (leftCol.RowStyles.Count > 0) leftCol.RowStyles[0] = new RowStyle(SizeType.Percent, 100f);
    }
   });

   var root = new TableLayoutPanel();
   root.Dock = DockStyle.Fill; root.ColumnCount = 1; root.RowCount = 3;
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   root.Controls.Add(header, 0, 0);
   root.Controls.Add(body, 0, 1);

   Controls.Add(root);

   // ---------- 交互 ----------
   add.Click += delegate { vm.AddStep("步骤 " + (vm.Steps.Count + 1)); RefreshList(); };
   rename.Click += delegate {
    if (steps.SelectedIndex < 0) { MessageBox.Show(FindForm(), "先在左边选一个步骤。", "重命名步骤", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
    using (var d = new InputDialog("重命名步骤", "新名字：", vm.Steps[steps.SelectedIndex].Name)) {
     if (d.ShowDialog(FindForm()) == DialogResult.OK && vm.RenameStep(steps.SelectedIndex, d.Value)) RefreshList();
    }
   };
   del.Click += delegate {
    if (steps.SelectedIndex < 0) { MessageBox.Show(FindForm(), "先在左边选一个步骤。", "删除步骤", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
    if (vm.RemoveStep(steps.SelectedIndex)) RefreshList();
   };
   up.Click += delegate { int i = steps.SelectedIndex; if (i > 0 && vm.MoveStep(i, -1)) { RefreshList(); steps.SelectedIndex = i - 1; } };
   down.Click += delegate { int i = steps.SelectedIndex; if (i >= 0 && vm.MoveStep(i, 1)) { RefreshList(); steps.SelectedIndex = i + 1; } };
   save.Click += delegate { state.Text = vm.Save(); RefreshList(); Notify(state.Text); };
   importTop.Click += delegate {
    using (var d = new OpenFileDialog()) {
     d.Filter = TaskPack.Filter;
     if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
     try {
      Cursor = Cursors.WaitCursor;
      state.Text = TaskPack.Import(vm, d.FileName);
     } catch (Exception ex) { state.Text = Errors.Format(Errors.File, "导入失败：" + ex.Message); Notify(state.Text); }
     finally { Cursor = Cursors.Default; }
     RefreshList(); name.Text = vm.TaskName; url.Text = vm.Url; Notify(state.Text);
    }
   };
   exportTop.Click += delegate {
    if (vm.Steps.Count == 0) { state.Text = "还没有步骤，先添加或示范一次"; Notify(state.Text); return; }
    using (var d = new SaveFileDialog()) {
     d.Filter = TaskPack.Filter;
     d.FileName = (string.IsNullOrEmpty(vm.TaskName) ? "任务" : vm.TaskName.Replace(" ", "")) + TaskPack.Extension;
     if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
     try {
      Cursor = Cursors.WaitCursor;
      state.Text = TaskPack.Export(vm, d.FileName);
     } catch (Exception ex) { state.Text = Errors.Format(Errors.File, "导出失败：" + ex.Message); }
     finally { Cursor = Cursors.Default; }
     Notify(state.Text);
    }
   };
   demo.Click += delegate {
    if (!vm.Host.IsConnected) {
     MessageBox.Show(FindForm(), "还没有打开课程。先在「一键长草」点「打开课程」并登录，再回来示范。", "还没有课程窗口", MessageBoxButtons.OK, MessageBoxIcon.Information);
     return;
    }
    using (var f = new DemoForm(vm.Host, vm.DemoCaptureMode, vm.DemoInputMode, false)) {
     if (f.ShowDialog(FindForm()) == DialogResult.OK) {
      string step = Convert.ToString(vm.AddStepFromDemo(f.ClickPoint, f.Expectation, f.Note, f.AnchorPath));
      state.Text = string.IsNullOrEmpty(step) ? "示范完成，但没有确认点击点" : "示范完成：" + step;
      Skin.AddLog(record, "示范完成：" + (string.IsNullOrEmpty(step) ? "未确认点击点" : step));
      RefreshList();
     }
    }
   };
   vm.LogAppended += delegate(string line) { Skin.AddLog(record, line); };
   RefreshList();
  }

  void Notify(string message) { var f = FindForm() as MainForm; if (f != null) f.Notify(message); }

  void RefreshList() {
   steps.BeginUpdate(); steps.Items.Clear();
   foreach (var s in vm.Steps) steps.Items.Add(s);
   steps.EndUpdate();
   if (steps.Items.Count > 0 && steps.SelectedIndex < 0) steps.SelectedIndex = 0;
   stepsEmpty.Visible = vm.Steps.Count == 0;
  }
 }
}
