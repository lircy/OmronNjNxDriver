using OMRON_EIP_NJ_NX_SERIES;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace TestOmronNjNxEipDriver.GUI
{
    /// <summary>
    /// OmronNjNxEipDriver (欧姆龙 NJ/NX 实机 EtherNet/IP) GUI 测试 demo —
    /// 按驱动值对象式 API 编写 (2026-11-13 句柄体系移除后改用符号路径):
    /// 连接/断开 (Connect → DeviceInformation), 离线 .smc2 建树 / 在线取树
    /// (Browse 惰性展开, BeforeExpand 现场展开), 单点读/写/文本写
    /// (PValue.Create 按 VarType 解析), 批量读写冒烟 (后台线程:
    /// 抽样批量读×2比对 + 至多3个BOOL取反写/读回/恢复)。
    /// 驱动日志经 ILogger 注入直接输出到日志区。
    /// 原生诊断窗 FormNativeDiag 按要求移除。
    /// </summary>
    public partial class Form1 : Form
    {
        private const string ProjectFilter = "Sysmac Studio 工程 (*.smc2)|*.smc2";

        /// <summary>TreeView 占位 dummy 节点, 用于给容器节点显示可展开箭头。</summary>
        private static readonly object DummyTag = new object();

        /// <summary>当前符号树是否已加载 (离线 .smc2 或在线)。</summary>
        private bool _treeLoaded = false;

        private readonly OmronNjNxEipDriver controller;

        public Form1()
        {
            InitializeComponent();
            // ILogger 注入 (公共属性方式): 驱动内部日志 (连接/断开/KeepAlive/符号树加载) 直接输出到日志区
            controller = new OmronNjNxEipDriver();
            controller.Logger = new GuiLogger(this);
            // 掉线/重连事件 (原生 EventHandler 三件套, 五家同形)。驱动缺省 Enabled=false,
            // 品牌 GUI 打开它, 拔网现场即可直接看到判死 → 退避重连 → 恢复这条链。
            controller.Reconnect.Enabled = true;
            controller.ConnectionLost += (s, ev) => AppendLog(">>> ConnectionLost fired (掉线, 重连开始前)");
            controller.Reconnecting += (s, ev) => AppendLog(">>> Reconnecting fired (第 " + controller.ReconnectAttempts + " 次尝试)");
            controller.Reconnected += (s, ev) => AppendLog(">>> Reconnected fired (重连成功)");
        }

        // ---------- 公共辅助 ----------

        internal void InvokeIfNeeded(Action action)
        {
            if (IsDisposed) return;
            // BeginInvoke 而非 Invoke: 驱动的重连事件从后台线程打来, 同步 Marshal 会撞上
            // UI 线程正停在 Disconnect 的有界 Join(3000) 里, 界面白等最多 3 秒。
            try { if (InvokeRequired) BeginInvoke(action); else action(); }
            catch { /* 窗口关闭过程中的回调 */ }
        }

        // 封送写在写手体内, 不写在调用点上: 驱动的重连事件与 ILogger 都会从非 UI 线程打进来,
        // 调用点包不全就漏 (漏一次界面少一行日志, 且被门面的 catch 吞成一条 Warning)。
        private void Log(string message)
        {
            InvokeIfNeeded(() =>
                tbLog.AppendText("[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] " + message + Environment.NewLine));
        }

        /// <summary>供注入的 ILogger (GuiLogger) 回写日志。</summary>
        internal void AppendLog(string message)
        {
            Log(message);
        }

        private void setStatus(string status)
        {
            InvokeIfNeeded(() => { lbStatus.Text = status; });
        }

        /// <summary>未连接则按界面参数自动连接; 返回是否可用。</summary>
        private bool EnsureConnected()
        {
            if (controller.IsConnected) return true;
            int port;
            if (!int.TryParse(tbPort.Text.Trim(), out port) || port <= 0) port = 44818;
            // 原生 Connect 返回 bool, 预期内失败不再抛异常, 原因走 LastErrorCode/LastErrorText。
            bool ok = controller.Connect(tbHost.Text.Trim(), port) && controller.IsConnected;
            if (ok)
            {
                Log("已连接 " + tbHost.Text.Trim()
                    + (controller.DeviceInformation != null
                        ? " (" + controller.DeviceInformation.DeviceName + " " + controller.DeviceInformation.Version + ")"
                        : ""));
                return true;
            }
            Log("连接失败 LastErrorCode = " + controller.LastErrorCode
                + ", 原因 = " + controller.LastErrorText);
            return false;
        }

        // ---------- 连接 ----------

        private void btnConnect_Click(object sender, EventArgs e)
        {
            setStatus("connecting...");
            if (EnsureConnected()) setStatus("connected");
            else setStatus("error");
        }

        private void btnDisconnect_Click(object sender, EventArgs e)
        {
            // 手动断开不清符号树: 树是加载态, 重连后保留的节点可直接继续展开与读写
            // (与另四家 GUI 同口径; 树只在重新加载成功时由 FillTree 整体替换)。
            setStatus("disconnecting...");
            controller.Disconnect();
            setStatus("disconnected");
        }

        // ---------- 符号树 (在线 / 离线 .smc2, 原生惰性树) ----------

        private void btnBrowse_Click(object sender, EventArgs e)
        {
            using (OpenFileDialog dlg = new OpenFileDialog { Filter = ProjectFilter })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    tbProject.Text = dlg.FileName;
            }
        }

        private void btnLoadProject_Click(object sender, EventArgs e)
        {
            string path = tbProject.Text.Trim();
            if (path.Length == 0 || !File.Exists(path))
            {
                Log("请先选择存在的 .smc2 工程文件");
                return;
            }
            try
            {
                setStatus("loading...");
                if (!controller.LoadSymbolsFromFile(path))
                {
                    setStatus("error");
                    Log("LoadSymbolsFromFile 失败");
                    return;
                }
                _treeLoaded = true;
                FillTree(Path.GetFileName(path));
                setStatus("load finished");
                Log("离线符号树已加载: " + path);
            }
            catch (Exception ex)
            {
                setStatus("error");
                Log("加载符号树失败: " + ex.Message);
            }
        }

        private void btnOnlineTree_Click(object sender, EventArgs e)
        {
            if (!EnsureConnected()) return;
            try
            {
                setStatus("loading online tree...");
                if (!controller.LoadSymbolsFromPLC())
                {
                    setStatus("error");
                    Log("LoadSymbolsFromPLC 失败 (未连接?)");
                    return;
                }
                _treeLoaded = true;
                FillTree(null);
                setStatus("online tree finished");
                Log("在线符号树已加载");
            }
            catch (Exception ex)
            {
                setStatus("error");
                Log("在线取树失败: " + ex.Message);
            }
        }

        /// <summary>把符号树根填入 TreeView: 首层 Browse(""), 容器节点挂占位 dummy。</summary>
        private void FillTree(string offlineFileName)
        {
            treeView1.BeginUpdate();
            treeView1.Nodes.Clear();
            TreeNode rootNode = treeView1.Nodes.Add(
                offlineFileName ?? (controller.DeviceInformation != null
                    ? controller.DeviceInformation.DeviceName + " (在线)"
                    : "在线树"));
            rootNode.Tag = string.Empty; // 根节点符号路径为空串
            try
            {
                AddChildren(rootNode, string.Empty);
            }
            catch (Exception ex)
            {
                Log("树填充异常: " + ex.Message);
            }
            rootNode.Expand();
            treeView1.EndUpdate();
        }

        /// <summary>Browse 符号路径并把子节点挂到 TreeNode 下; 容器类型挂占位 dummy 以显示展开箭头。</summary>
        private void AddChildren(TreeNode parentNode, string parentPath)
        {
            foreach (SymbolNode item in controller.Browse(parentPath))
            {
                TreeNode node = parentNode.Nodes.Add(item.Name);
                node.Tag = item;
                if (item.IsContainer)
                {
                    node.Nodes.Add(new TreeNode("(展开中…)") { Tag = DummyTag });
                }
            }
        }

        private void treeView1_BeforeExpand(object sender, TreeViewCancelEventArgs e)
        {
            // 惰性展开: 首次展开容器节点时经 Browse 现场构建子节点 (占位 dummy 触发)
            TreeNode node = e.Node;
            if (node == null || node.Tag == null || node.Tag == DummyTag) return;
            if (node.Nodes.Count == 1 && node.Nodes[0].Tag == DummyTag)
            {
                node.Nodes.Clear();
                SymbolNode item = node.Tag as SymbolNode;
                if (item != null)
                {
                    try { AddChildren(node, item.SymbolPath); }
                    catch (Exception ex) { Log("展开节点失败: " + ex.Message); }
                }
            }
        }

        private void treeView1_AfterSelect(object sender, TreeViewEventArgs e)
        {
            SymbolNode item = e.Node == null ? null : e.Node.Tag as SymbolNode;
            if (item == null)
            {
                tbSymbol.Text = string.Empty;
                tbDatatype.Text = string.Empty;
                return;
            }
            tbSymbol.Text = item.SymbolPath;
            tbDatatype.Text = item.Datatype.ToString();
        }

        /// <summary>
        /// 读写前的权限提示: 树节点名不带权限, 只在操作类型与变量声明的访问权限明显不匹配时弹窗。
        /// 只提示不拦 —— 提示后照常发请求, 最终裁判是设备返回值; None 是缺省值 (在线取树不回报权限) 无信息可判, 不提示。
        /// </summary>
        private void WarnAccessMismatch(string symbol, bool writing)
        {
            TreeNode selected = treeView1.SelectedNode;
            SymbolNode item = selected == null ? null : selected.Tag as SymbolNode;
            if (item == null || item.SymbolPath != symbol || item.Access == AccessRight.None) return;
            string message = null;
            if (writing && item.Access == AccessRight.Read) message = "变量只读不可写";
            else if (!writing && item.Access == AccessRight.Write) message = "变量只写不可读";
            if (message == null) return;
            Log("权限提示: " + symbol + " —— " + message + " (仍按操作请求发出)");
            MessageBox.Show(this, message + "。" + Environment.NewLine + Environment.NewLine + "变量: " + symbol,
                "权限提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // ---------- 读写 (原生 API) ----------

        private void btnRead_Click(object sender, EventArgs e)
        {
            if (!EnsureConnected()) return;
            string symbol = tbSymbol.Text.Trim();
            if (symbol.Length == 0) return;
            WarnAccessMismatch(symbol, false);
            // 原生读的预期内失败返回 false + 逐实例错误账, 不再抛异常, 边界不留 try
            var names = new List<string> { symbol };
            List<PValue> values;
            bool ok = controller.Read(names, out values) && values != null && values.Count > 0;
            string text = ok ? values[0].DisplayText : "(失败: " + controller.LastErrorText + ")";
            Log("读 " + symbol + " = " + text);
        }

        private void btnWrite_Click(object sender, EventArgs e)
        {
            DoWrite(false);
        }

        private void btnWriteText_Click(object sender, EventArgs e)
        {
            DoWrite(true);
        }

        /// <summary>单点写: asText=true 时按文本原样传入 (STRING/数值字符串),
        /// 否则按类型文本解析。PValue.Create 内部完成类型转换。</summary>
        private void DoWrite(bool asText)
        {
            if (!EnsureConnected()) return;
            string symbol = tbSymbol.Text.Trim();
            if (symbol.Length == 0) return;
            WarnAccessMismatch(symbol, true);
            try
            {
                VarType type;
                if (!Enum.TryParse(tbDatatype.Text.Trim(), out type))
                {
                    Log("无法解析数据类型: " + tbDatatype.Text);
                    return;
                }
                object raw = asText ? (object)tbValue.Text : ParseTypedText(type, tbValue.Text);
                PValue pv = PValue.Create(type, raw);
                bool ok = controller.Write(symbol, pv);
                Log((asText ? "文本写 " : "写 ") + symbol + " ← " + tbValue.Text + " : "
                    + (ok ? "成功" : "失败: " + controller.LastErrorText));
            }
            catch (Exception ex)
            {
                Log((asText ? "文本写" : "写") + "异常: " + ex.Message);
            }
        }

        /// <summary>按 Omron 类型解析输入文本 (STRING 原样返回)。</summary>
        private static object ParseTypedText(VarType type, string text)
        {
            switch (type)
            {
                case VarType.BOOL: return bool.Parse(text);
                case VarType.SINT: return sbyte.Parse(text);
                case VarType.INT: return short.Parse(text);
                case VarType.DINT: return int.Parse(text);
                case VarType.LINT: return long.Parse(text);
                case VarType.USINT:
                case VarType.BYTE: return byte.Parse(text);
                case VarType.UINT:
                case VarType.WORD: return ushort.Parse(text);
                case VarType.UDINT:
                case VarType.DWORD: return uint.Parse(text);
                case VarType.ULINT:
                case VarType.LWORD: return ulong.Parse(text);
                case VarType.REAL: return float.Parse(text);
                case VarType.LREAL: return double.Parse(text);
                case VarType.STRING: return text;
                // TIME 按毫秒入参 (工厂 ×1e6 转纳秒); NSEC 族为纳秒时间戳原值
                case VarType.TIME: return long.Parse(text);
                case VarType.DATE_NSEC:
                case VarType.TIME_NSEC:
                case VarType.DATE_AND_TIME_NSEC:
                case VarType.TIME_OF_DAY_NSEC: return ulong.Parse(text);
                default: return Convert.ChangeType(text, typeof(string));
            }
        }

        // ---------- 读写冒烟 (后台线程) ----------

        private void btnSmoke_Click(object sender, EventArgs e)
        {
            if (!_treeLoaded)
            {
                Log("冒烟需要符号树: 请先加载 .smc2 工程或点击\"在线取树\"");
                return;
            }
            if (!EnsureConnected()) return;
            btnSmoke.Enabled = false;
            setStatus("smoke running...");
            TreeNode selected = treeView1.SelectedNode;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    // 收集叶子 (默认从根出发, 有选中节点则从选中节点出发), 至多 100 个
                    var leaves = new List<SymbolNode>();
                    SymbolNode startItem = selected == null ? null : selected.Tag as SymbolNode;
                    string startPath = startItem != null ? startItem.SymbolPath : string.Empty;
                    CollectLeaves(startPath, leaves, 100);
                    InvokeIfNeeded(() => Log(string.Format(
                        "冒烟: 自 {0} 收集叶子 {1} 个, 批量读 ×2 比对...",
                        startItem == null ? "根" : startItem.Name, leaves.Count)));
                    if (leaves.Count == 0)
                    {
                        InvokeIfNeeded(() => { Log("冒烟: 无叶子可读"); setStatus("smoke done"); });
                        return;
                    }

                    var names = new List<string>();
                    foreach (SymbolNode item in leaves)
                    {
                        string symbol = item.SymbolPath;
                        names.Add(symbol);
                    }
                    List<PValue> values1 = null, values2 = null;
                    bool ok1 = controller.Read(names, out values1);
                    bool ok2 = controller.Read(names, out values2);
                    if (!ok1 || !ok2)
                    {
                        // 批量读失败容错 (常见于模拟器/PLC 的 tag 库不全):
                        // 逐标签探活剔除坏点, 可读子集重试
                        InvokeIfNeeded(() => Log("冒烟: 批量读失败, 逐标签剔除坏点后重试..."));
                        var good = new List<string>();
                        foreach (string name in names)
                        {
                            var one = new List<string> { name };
                            List<PValue> probe;
                            if (controller.Read(one, out probe)) good.Add(name);
                            else
                            {
                                string bad = name;
                                InvokeIfNeeded(() => Log("冒烟: 剔除不可读标签 " + bad));
                            }
                        }
                        names = good;
                        if (names.Count > 0)
                        {
                            ok1 = controller.Read(names, out values1);
                            ok2 = controller.Read(names, out values2);
                        }
                    }
                    if (names.Count == 0)
                    {
                        InvokeIfNeeded(() => { Log("冒烟: 无可读标签, 批量读比对跳过"); setStatus("error"); });
                        return;
                    }
                    if (!ok1 || !ok2)
                    {
                        InvokeIfNeeded(() => Log(string.Format(
                            "冒烟: 批量读失败 LastErrorCode={0} LastErrorText={1}",
                            controller.LastErrorCode, controller.LastErrorText)));
                        InvokeIfNeeded(() => setStatus("error"));
                        return;
                    }
                    int mismatch = 0;
                    for (int i = 0; i < names.Count; i++)
                    {
                        string t1 = values1[i] == null ? "(null)" : values1[i].DisplayText;
                        string t2 = values2[i] == null ? "(null)" : values2[i].DisplayText;
                        if (t1 != t2)
                        {
                            mismatch++;
                            InvokeIfNeeded(() => Log(string.Format(
                                "  不一致: {0}: [{1}] vs [{2}]", names[i], t1, t2)));
                        }
                    }
                    InvokeIfNeeded(() => Log(mismatch == 0
                        ? "冒烟: 批量读 ×2 全部一致"
                        : string.Format("冒烟: 批量读 ×2 有 {0} 项不一致", mismatch)));

                    // BOOL 写往返: 取反写 → 读回校验 → 恢复原值
                    var rnd = new Random();
                    var boolLeaves = leaves.WhereType(VarType.BOOL, rnd);
                    foreach (SymbolNode item in boolLeaves)
                    {
                        string symbol = item.SymbolPath;
                        try
                        {
                            var one = new List<string> { symbol };
                            List<PValue> before;
                            if (!controller.Read(one, out before) || before == null || before.Count == 0)
                            {
                                InvokeIfNeeded(() => Log("  BOOL 往返 读取失败: " + symbol));
                                continue;
                            }
                            // 读成功不等于取到值: 设备对合法地址也可以回空值 (ValueNull /
                            // BoxedValue=null)。原值未知就不能落笔 —— 否则下面"恢复原值"会把
                            // 猜出来的 false 当真值刷进设备。
                            if (before[0] == null || !(before[0].GetBoxedValue() is bool))
                            {
                                InvokeIfNeeded(() => Log("  BOOL 往返 无值可读: " + symbol));
                                continue;
                            }
                            bool cur = (bool)before[0].GetBoxedValue();
                            bool target = !cur;
                            if (!controller.Write(symbol, PValue.Create(VarType.BOOL, target)))
                            {
                                InvokeIfNeeded(() => Log("  BOOL 往返 写入失败: " + symbol));
                                continue;
                            }
                            List<PValue> after;
                            bool ok = controller.Read(one, out after) && after != null && after.Count > 0
                                && after[0] != null && after[0].GetBoxedValue() is bool
                                && (bool)after[0].GetBoxedValue() == target;
                            controller.Write(symbol, PValue.Create(VarType.BOOL, cur));
                            InvokeIfNeeded(() => Log(string.Format(
                                "  BOOL 往返 {0}: {1} → {2} 读回{3}, 已恢复",
                                symbol, cur, target, ok ? "校验通过" : "校验失败")));
                        }
                        catch (Exception ex)
                        {
                            InvokeIfNeeded(() => Log("  BOOL 往返异常 " + symbol + ": " + ex.Message));
                        }
                    }
                    InvokeIfNeeded(() => setStatus("smoke done"));
                }
                catch (Exception ex)
                {
                    InvokeIfNeeded(() => { Log("冒烟异常: " + ex.Message); setStatus("error"); });
                }
                finally
                {
                    InvokeIfNeeded(() => btnSmoke.Enabled = true);
                }
            });
        }

        /// <summary>递归 Browse 收集叶子, 至多 max 个。</summary>
        private void CollectLeaves(string path, List<SymbolNode> leaves, int max)
        {
            if (leaves.Count >= max) return;
            foreach (SymbolNode item in controller.Browse(path))
            {
                if (leaves.Count >= max) return;
                if (item.IsContainer)
                {
                    CollectLeaves(item.SymbolPath, leaves, max);
                }
                else
                {
                    leaves.Add(item);
                }
            }
        }

        private void Form1_FormClosed(object sender, FormClosedEventArgs e)
        {
            try { controller.Dispose(); } catch { }
        }
    }

    /// <summary>SymbolNode 扩展: 按类型过滤并随机抽样 (冒烟 BOOL 往返用)。</summary>
    internal static class SmokeExtensions
    {
        public static List<SymbolNode> WhereType(this List<SymbolNode> items, VarType type, Random rnd)
        {
            var matched = items.FindAll(i => i.Datatype == type);
            // 随机取至多 3 个
            var result = new List<SymbolNode>();
            while (matched.Count > 0 && result.Count < 3)
            {
                int idx = rnd.Next(matched.Count);
                result.Add(matched[idx]);
                matched.RemoveAt(idx);
            }
            return result;
        }
    }

    /// <summary>演示 ILogger 注入: 驱动内部日志输出到 GUI 日志区。</summary>
    internal class GuiLogger : ILogger
    {
        private readonly Form1 _form;

        public GuiLogger(Form1 form)
        {
            _form = form;
        }

        public IDisposable BeginScope<TState>(TState state) { return null; }
        public bool IsEnabled(LogLevel logLevel) { return true; }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception exception, Func<TState, Exception, string> formatter)
        {
            if (formatter == null) return;
            string msg = formatter(state, exception);
            if (string.IsNullOrEmpty(msg)) return;
            _form.InvokeIfNeeded(() =>
                _form.AppendLog("[驱动] [" + logLevel + "] " + msg));
        }
    }
}
