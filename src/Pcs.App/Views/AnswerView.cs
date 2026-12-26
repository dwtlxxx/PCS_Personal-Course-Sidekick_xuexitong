using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace Pcs {
 public sealed class AnswerView : UserControl {
  readonly AnswerViewModel vm;
  readonly SelectBox channel, provider;
  readonly TextBox endpoint, model, key, webUrl;
  readonly NumericUpDown conf;
  readonly TextBox result;
  readonly TextBox records;   // 6.5.3：图像识别记录（只读）
  readonly Label state, pairHint;
  readonly LogView log;
  readonly Button test, cancel, saveCfg, recordsRefresh;
  readonly Label resultEmpty;
  readonly BusyBar busy;

  public AnswerView(AnswerViewModel vm) {
   this.vm = vm;
   AppTheme.ApplyPage(this);
   Font = AppTheme.Body;

   busy = new BusyBar();
   var header = new PageHeader("答题设置", "");

   // ---------- 左：接口配置 ----------
   var cfgCard = Skin.Card("接口配置", "填好配置 → 测试接口 → 截取题目 → 发送并答题");
   var cfg = Skin.Params(128);
   channel = Skin.Combo(vm.ChannelList);
   channel.SelectedIndex = Math.Max(0, Array.IndexOf(vm.ChannelList, vm.Channel));
   channel.SelectedIndexChanged += delegate { vm.SetChannel(channel.Text); ApplyChannel(); };
   Skin.AddRow(cfg, "调用方式", channel, "");

   provider = Skin.Combo(vm.ProviderList);
   provider.SelectedIndex = Math.Max(0, Array.IndexOf(vm.ProviderList, vm.Provider));
   provider.SelectedIndexChanged += delegate {
    vm.SetProvider(provider.Text); endpoint.Text = vm.Endpoint;
    if (string.IsNullOrEmpty(model.Text)) { string dm = vm.ProviderModelFor(provider.Text); if (dm.Length > 0) { model.Text = dm; vm.Model = dm; } }
   };
   Skin.AddRow(cfg, "服务商", provider, "");

   endpoint = Skin.Input(vm.Endpoint);
   endpoint.TextChanged += delegate { vm.Endpoint = endpoint.Text; };
   Skin.AddRow(cfg, "接口地址", Skin.InputShell(endpoint, AppTheme.ControlHeight), "");

   model = Skin.Input(vm.Model);
   model.TextChanged += delegate { vm.Model = model.Text; };
   Skin.AddRow(cfg, "模型", Skin.InputShell(model, AppTheme.ControlHeight), "");

   key = Skin.Input(vm.ApiKey);
   key.UseSystemPasswordChar = true;
   key.TextChanged += delegate { vm.ApiKey = key.Text; };
   Skin.AddRow(cfg, "密钥", Skin.InputShell(key, AppTheme.ControlHeight), "");

   webUrl = Skin.Input(vm.WebUrl);
   webUrl.TextChanged += delegate { vm.WebUrl = webUrl.Text; };
   Skin.AddRow(cfg, "网页版地址", Skin.InputShell(webUrl, AppTheme.ControlHeight), "");


   conf = Skin.Number(vm.ConfidencePercent, 0, 100);
   conf.ValueChanged += delegate { vm.ConfidencePercent = (int)conf.Value; };
   Skin.AddRow(cfg, "置信度门槛", Skin.InputShell(conf, AppTheme.ControlHeight), "");

   var bar = new FlowLayoutPanel();
   bar.Dock = DockStyle.Fill; bar.AutoSize = true; bar.WrapContents = true; bar.Margin = new Padding(0, AppTheme.S4, 0, 0);
   test = Skin.Ghost("测试接口");
   saveCfg = Skin.Ghost("保存配置");
   cancel = Skin.Ghost("取消");
   recordsRefresh = Skin.Ghost("刷新识别记录");
   bar.Controls.Add(test); bar.Controls.Add(saveCfg); bar.Controls.Add(cancel); bar.Controls.Add(recordsRefresh);
   cfg.RowCount = cfg.RowCount + 1;
   cfg.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   cfg.Controls.Add(bar, 1, cfg.RowCount - 1);
   cfg.SetColumnSpan(bar, 2);   // 5.29.0：按钮条跨两列（原来只给第 2 列 281 宽 → 「取消」被挤到第二行）

   pairHint = new Label(); pairHint.Visible = false;

   cfgCard.Body.Controls.Add(cfg);
   cfgCard.Margin = new Padding(0, 0, 0, AppTheme.S16);
   cfgCard.UseAutoHeight();

   // ---------- 6.5.3：左列下方：图像识别记录（只读）----------
   // 视觉复核 / 图像识别填写落盘的 visual-*.json，最近 5 条；时间、kind、是否通过、逐题 expected/observed/checked。
   var recordsCard = Skin.Card("图像识别记录（只读）", "");
   recordsCard.Name = "visualRecordsCard";
   records = new TextBox();
   records.Name = "visualRecords";
   records.Multiline = true; records.ReadOnly = true; records.ScrollBars = ScrollBars.Vertical;
   records.BorderStyle = BorderStyle.None; records.BackColor = AppTheme.Surface; records.ForeColor = AppTheme.TextPrimary;
   records.Font = AppTheme.MonoFont; records.Text = ""; records.TabStop = false;
   var recordsHost = (Panel)Skin.Outlined(records, AppTheme.S10);
   recordsHost.Dock = DockStyle.Top; recordsHost.Height = AppTheme.Px(236);
   recordsCard.Body.Controls.Add(recordsHost);
   recordsCard.UseAutoHeight();
   recordsCard.Margin = new Padding(0, 0, 0, 0);

   // ---------- 右：结果 + 日志 ----------
   var rightGrid = new TableLayoutPanel();
   rightGrid.Dock = DockStyle.Fill; rightGrid.ColumnCount = 1; rightGrid.RowCount = 2;
   rightGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));   // 5.22.0：原来写死 Absolute 360（窗口一变就压扁日志）
   rightGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

   var resultCard = Skin.Card("答题结果", "答案、置信度与需要人工确认的提示都会写在这里");
   state = new Label();
   state.AutoSize = false; state.Dock = DockStyle.Top; state.Height = AppTheme.Px(24);
   state.Font = AppTheme.Small; state.ForeColor = AppTheme.TextTertiary; state.TextAlign = ContentAlignment.MiddleLeft; state.AutoEllipsis = true;
   result = new TextBox();
   result.Multiline = true; result.ScrollBars = ScrollBars.Vertical; result.Dock = DockStyle.Fill;
   result.BorderStyle = BorderStyle.None; result.BackColor = AppTheme.Surface; result.ForeColor = AppTheme.TextPrimary;
   result.Font = AppTheme.Body; result.Text = ""; result.Margin = new Padding(0, AppTheme.S4, 0, 0);
   var resultHost = (Panel)Skin.Outlined(result, AppTheme.S10);
   resultHost.Dock = DockStyle.Fill;
   resultEmpty = new Label();
   resultEmpty.Dock = DockStyle.Fill; resultEmpty.TextAlign = ContentAlignment.MiddleCenter;
   resultEmpty.Font = AppTheme.Small; resultEmpty.ForeColor = AppTheme.TextTertiary;
   resultEmpty.BackColor = AppTheme.Surface;
   resultEmpty.Text = "还没有结果。\n先点右上角「截取题目」，再点「发送并答题」。";
   resultHost.Controls.Add(resultEmpty);
   resultEmpty.BringToFront();
   resultCard.Body.Controls.Add(resultHost);
   resultCard.Body.Controls.Add(state);

   var logCard = Skin.Card("接口与答题日志", "每次请求的参数、耗时与错误原因");
   log = Skin.LogBox("尚无记录。填好接口配置后点「测试接口」，或直接「截取题目」再「发送并答题」。");
   logCard.Body.Controls.Add(log);

   resultCard.Margin = new Padding(0, 0, 0, AppTheme.S16);
   logCard.Margin = new Padding(0);
   rightGrid.Margin = new Padding(0);
   rightGrid.Controls.Add(resultCard, 0, 0);
   rightGrid.Controls.Add(logCard, 0, 1);

   var body = new TableLayoutPanel();
   body.Dock = DockStyle.Fill; body.ColumnCount = 2; body.RowCount = 1;
   body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46f));
   body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54f));
   body.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   var leftCol = new TableLayoutPanel();
   leftCol.Dock = DockStyle.Fill; leftCol.ColumnCount = 1; leftCol.RowCount = 2;
   leftCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // 5.22.0：空的 Percent 行去掉
   leftCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // 6.5.3：图像识别记录卡片
   leftCol.Margin = new Padding(0, 0, AppTheme.S16, 0);
   leftCol.Controls.Add(cfgCard, 0, 0);
   leftCol.Controls.Add(recordsCard, 0, 1);
   body.Controls.Add(leftCol, 0, 0);
   body.Controls.Add(rightGrid, 1, 0);
   // 5.25.0：窄 → 单列（答题结果 260 高、日志 220 高）
   Reflow.TwoColumns(body, leftCol, rightGrid, 46f, 54f, AppTheme.Px(900), delegate(bool st) {
    if (st) {
     leftCol.Dock = DockStyle.Top; leftCol.AutoSize = true; leftCol.AutoSizeMode = AutoSizeMode.GrowAndShrink;
     rightGrid.Dock = DockStyle.Top; rightGrid.AutoSize = true; rightGrid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
     if (rightGrid.RowStyles.Count > 1) {
      rightGrid.RowStyles[0] = new RowStyle(SizeType.Absolute, AppTheme.Px(260));
      rightGrid.RowStyles[1] = new RowStyle(SizeType.Absolute, AppTheme.Px(220));
     }
    } else {
     rightGrid.AutoSize = false; rightGrid.Dock = DockStyle.Fill;
     if (rightGrid.RowStyles.Count > 1) {
      rightGrid.RowStyles[0] = new RowStyle(SizeType.Percent, 50f);
      rightGrid.RowStyles[1] = new RowStyle(SizeType.Percent, 50f);
     }
     leftCol.AutoSize = false; leftCol.Dock = DockStyle.Fill;
    }
   });

   var root = new TableLayoutPanel();
   root.Dock = DockStyle.Fill; root.ColumnCount = 1; root.RowCount = 4;
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
   root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   root.Controls.Add(header, 0, 0);
   root.Controls.Add(busy, 0, 1);
   root.Controls.Add(body, 0, 2);

   Controls.Add(root);

   // ---------- 交互 ----------
   saveCfg.Click += delegate { vm.SaveSettings(); state.Text = "配置已保存"; Notify("接口配置已保存（密钥已加密）"); };
   test.Click += delegate { RunBusy(delegate { state.Text = vm.TestConnection(); }, "正在测试接口…"); };
   cancel.Click += delegate { vm.Cancel(); };
   recordsRefresh.Click += delegate { ReloadRecords(); state.Text = "已刷新图像识别记录"; };
   vm.LogAppended += delegate(string line) {
    if (InvokeRequired) { try { BeginInvoke((Action)delegate { Skin.AddLog(log, line); }); } catch (Exception) { } return; }
    Skin.AddLog(log, line);
   };

   endpoint.Text = vm.Endpoint;
   if (provider.SelectedIndex < 0) provider.SelectedIndex = 0;
   ApplyChannel();
   UpdateResult();
   resultEmpty.BringToFront();
   ReloadRecords();
  }

  // 6.5.3：切回「答题设置」页时刷新（答题后新写进 quizcalib 的 visual-*.json 要能马上看到）。
  protected override void OnVisibleChanged(EventArgs e) {
   base.OnVisibleChanged(e);
   if (Visible) ReloadRecords();
  }

  void ReloadRecords() {
   string text = "";
   try { text = FormatVisualRecords(Path.Combine(CoursePilot.Store.Data, "quizcalib"), 5); }
   catch (Exception ex) { text = "读取图像识别记录失败：" + ex.Message; }
   if (records.Text != text) records.Text = text;
   try { records.SelectionStart = 0; records.SelectionLength = 0; } catch (Exception) { }
  }

  // 6.5.3：把「个人配置\data\quizcalib\visual-*.json」最近 max 条格式化成只读文本。
  // 每条：时间 / kind / 是否通过 / 逐题 expected、observed、checked（+ agree / note）。
  public static string FormatVisualRecords(string dir, int max) {
   if (max < 1) max = 1;
   if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return EmptyRecordsText;
   string[] files = Directory.GetFiles(dir, "visual-*.json");
   Array.Sort(files, StringComparer.OrdinalIgnoreCase);
   Array.Reverse(files);
   StringBuilder sb = new StringBuilder();
   int shown = 0;
   for (int i = 0; i < files.Length && shown < max; i++) {
    Dictionary<string, object> d = null;
    try { d = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(files[i], Encoding.UTF8)) as Dictionary<string, object>; }
    catch (Exception) { d = null; }
    if (d == null) continue;
    if (shown > 0) sb.Append("\n");
    sb.Append(VisualRecordText(d, shown + 1));
    shown++;
   }
   if (shown == 0) return EmptyRecordsText;
   sb.Append("\n\n显示最近 ").Append(shown).Append(" 条 / 共 ").Append(files.Length).Append(" 条（只读）");
   return sb.ToString();
  }

  const string EmptyRecordsText = "还没有图像识别记录。\n完成一次视觉复核或图像识别填写后，记录会出现在这里。";

  static string VisualField(Dictionary<string, object> d, string key) {
   object v; return d.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : "";
  }

  static bool VisualFlag(Dictionary<string, object> d, string key) {
   object v; if (!d.TryGetValue(key, out v) || v == null) return false;
   if (v is bool) return (bool)v;
   return string.Equals(Convert.ToString(v), "true", StringComparison.OrdinalIgnoreCase);
  }

  static string VisualShow(string s) { return string.IsNullOrEmpty(s) ? "（空）" : s; }

  static string VisualRecordText(Dictionary<string, object> d, int seq) {
   StringBuilder sb = new StringBuilder();
   string kind = VisualField(d, "kind");
   string kindName = kind == "review" ? "review（视觉复核）" : (kind == "fill" ? "fill（图像识别填写）" : (kind.Length > 0 ? kind : "kind?"));
   int total = 0; int.TryParse(VisualField(d, "total"), out total);
   sb.Append("[").Append(seq).Append("] ").Append(VisualField(d, "time")).Append("  ").Append(kindName).Append("  ").Append(VisualFlag(d, "passed") ? "通过" : "未通过");
   if (total > 0) sb.Append("  ").Append(total).Append(" 题");
   sb.Append("\n");
   string msg = VisualField(d, "message");
   if (msg.Length > 0) sb.Append("    说明：").Append(msg).Append("\n");
   object rowsObj; object[] rows = d.TryGetValue("rows", out rowsObj) ? rowsObj as object[] : null;
   if (rows == null || rows.Length == 0) sb.Append("    （没有逐题记录）\n");
   else {
    for (int i = 0; i < rows.Length; i++) {
     Dictionary<string, object> row = rows[i] as Dictionary<string, object>;
     if (row == null) continue;
     bool agree = VisualFlag(row, "agree");
     string note = VisualField(row, "note");
     sb.Append("    第").Append(VisualField(row, "number")).Append("题  expected=").Append(VisualShow(VisualField(row, "expected")))
      .Append("  observed=").Append(VisualShow(VisualField(row, "observed")))
      .Append("  checked=").Append(VisualShow(VisualField(row, "checked")))
      .Append(agree ? "  ✓" : "  ✗");
     if (!agree && note.Length > 0) sb.Append("  ").Append(note);
     sb.Append("\n");
    }
   }
   return sb.ToString();
  }

  void ApplyChannel() {
   bool api = channel.SelectedIndex == 0;
   endpoint.Enabled = api; model.Enabled = api; key.Enabled = api; provider.Enabled = api;
   pairHint.Text = api
    ? "填好地址/密钥 → 测试接口通过后再答题。"
    : "网页通道：自动开「网页版地址」标签，贴图提问、读回复；首次要登录。";
  }

  void UpdateResult() {
   result.Text = vm.ResultText;
   bool empty = string.IsNullOrEmpty(vm.ResultText);
   resultEmpty.Visible = empty;
   result.Visible = !empty;
  }

  void RunBusy(Action work, string busyText) {
   if (vm.Busy) { state.Text = "正在处理，请稍候…"; return; }
   busy.Start();
   Enable(false);
   state.Text = busyText;
   var worker = new Thread(delegate() {
    try { work(); } catch (Exception ex) { vm.AddLog("操作失败：" + ex.Message); }
    try {
     BeginInvoke((Action)delegate {
      Enable(true);
      busy.Stop();
      state.Text = string.IsNullOrEmpty(vm.ResultText) ? "就绪" : "完成";
      UpdateResult();
     });
    } catch (Exception) { }
   });
   worker.IsBackground = true;
   worker.SetApartmentState(ApartmentState.STA);
   worker.Start();
  }

  void Notify(string message) { var f = FindForm() as MainForm; if (f != null) f.Notify(message); }

  void Enable(bool on) {
   test.Enabled = on; saveCfg.Enabled = on; cancel.Enabled = !on;
  }
 }
}
