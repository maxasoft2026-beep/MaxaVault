using System.Drawing;
using System.Runtime.InteropServices;
using System.Security;
using MaxaVault.App.Localization;
using WF = System.Windows.Forms;

namespace MaxaVault.App.Security;

/// <summary>
/// Б4а (29.11.2026): паролата се пише на ОТДЕЛЕН работен плот – като прозореца на UAC и „Secure Desktop“ на
/// KeePass. Обикновените кейлогъри (клавиатурни куки, четене на прозорци, снимки на екрана) работят на
/// работния плот на потребителя и не виждат какво се пише тук. Срещу вирус с администраторски права или
/// драйвер за клавиатурата това НЕ помага.
/// Прозорецът е в собствена нишка (прозорците на една нишка са на един работен плот), паролите се връщат
/// като SecureString. След затваряне – винаги обратно към обикновения работен плот.
/// </summary>
public static class SecureDesktop
{
    public sealed record Result(SecureString Password, SecureString? Hidden);

    /// <summary>Защитеният работен плот не може да се създаде или покаже – тогава паролата се пише в обикновеното поле.</summary>
    public sealed class UnavailableException(string message) : Exception(message);

    /// <summary>Колко дълго чака паролата, преди сам да се затвори (за да не „заключи“ екрана).</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    /// <summary>Показва защитения екран. null = отказ (или изтекло време).</summary>
    public static Task<Result?> PromptAsync(string fileName, bool askHidden)
    {
        var tcs = new TaskCompletionSource<Result?>(TaskCreationOptions.RunContinuationsAsynchronously);
        IntPtr old = GetThreadDesktop(GetCurrentThreadId());
        IntPtr desk = CreateDesktop("MaxaVault_" + Guid.NewGuid().ToString("N"), IntPtr.Zero, IntPtr.Zero, 0, GenericAll, IntPtr.Zero);
        if (desk == IntPtr.Zero)
        {
            tcs.SetException(new UnavailableException($"CreateDesktop: {Marshal.GetLastWin32Error()}"));
            return tcs.Task;
        }

        var thread = new Thread(() =>
        {
            Result? result = null;
            Exception? error = null;
            bool switched = false;
            try
            {
                if (!SetThreadDesktop(desk)) throw new UnavailableException($"SetThreadDesktop: {Marshal.GetLastWin32Error()}");
                if (!SwitchDesktop(desk)) throw new UnavailableException($"SwitchDesktop: {Marshal.GetLastWin32Error()}");
                switched = true;
                using var form = new SecurePasswordForm(fileName, askHidden);
                form.ShowDialog();
                result = form.Result;
            }
            catch (Exception ex) { error = ex is UnavailableException ? ex : new UnavailableException(ex.Message); }
            finally
            {
                if (switched) SwitchDesktop(old); // винаги обратно към работния плот на потребителя
                if (error != null) tcs.TrySetException(error); else tcs.TrySetResult(result);
            }
        })
        { IsBackground = true, Name = "MaxaVault secure desktop" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        _ = tcs.Task.ContinueWith(_ => { thread.Join(3000); CloseDesktop(desk); }, TaskScheduler.Default);
        return tcs.Task;
    }

    /// <summary>
    /// Прозорецът на защитения екран – Windows Forms, а не WPF: WPF прозорец в друга нишка пак чете темата на
    /// програмата от главната нишка („The calling thread cannot access this object…“ – видяно от Оги, 29.11.2026).
    /// Текстовете – направо от Loc.
    /// </summary>
    private sealed class SecurePasswordForm : WF.Form
    {
        private readonly SecureTextBox _pw = new();
        private readonly SecureTextBox? _hidden;
        private readonly WF.Timer _timer = new() { Interval = (int)Timeout.TotalMilliseconds };
        public Result? Result { get; private set; }

        public SecurePasswordForm(string fileName, bool askHidden)
        {
            var L = Loc.Instance;
            Text = "MaxaVault";
            FormBorderStyle = WF.FormBorderStyle.None;
            WindowState = WF.FormWindowState.Maximized;
            TopMost = true;
            ShowInTaskbar = false;
            AutoScaleMode = WF.AutoScaleMode.Dpi;
            BackColor = Color.FromArgb(0x10, 0x14, 0x1C);
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 11f);
            KeyPreview = true;

            var panel = new WF.TableLayoutPanel
            {
                ColumnCount = 1, AutoSize = true, AutoSizeMode = WF.AutoSizeMode.GrowAndShrink,
                Anchor = WF.AnchorStyles.None, BackColor = BackColor,
            };
            WF.Label Lbl(string t, float size = 11f, bool bold = false, int top = 0) => new()
            {
                Text = t, AutoSize = true, MaximumSize = new Size(520, 0), ForeColor = Color.White,
                Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular), Margin = new WF.Padding(0, top, 0, 4),
            };
            panel.Controls.Add(Lbl("MaxaVault", 20f, true));
            panel.Controls.Add(Lbl(L["Sec_Info"], 10f));
            panel.Controls.Add(Lbl(System.IO.Path.GetFileName(fileName), 10f, top: 8));
            panel.Controls.Add(Lbl(L["Open_Password"], top: 12));
            _pw.Width = 520;
            panel.Controls.Add(_pw);
            if (askHidden)
            {
                _hidden = new SecureTextBox { Width = 520 };
                panel.Controls.Add(Lbl(L["Open_ProtectHidden"], top: 12));
                panel.Controls.Add(_hidden);
            }
            var ok = new WF.Button { Text = L["Btn_Open"], AutoSize = true, BackColor = Color.FromArgb(0x2B, 0x5C, 0xC8), FlatStyle = WF.FlatStyle.Flat, Padding = new WF.Padding(12, 4, 12, 4) };
            var cancel = new WF.Button { Text = L["Btn_Cancel"], AutoSize = true, FlatStyle = WF.FlatStyle.Flat, Padding = new WF.Padding(12, 4, 12, 4), DialogResult = WF.DialogResult.Cancel };
            ok.Click += (_, _) => Accept();
            var buttons = new WF.FlowLayoutPanel { FlowDirection = WF.FlowDirection.RightToLeft, AutoSize = true, Dock = WF.DockStyle.Fill, Margin = new WF.Padding(0, 16, 0, 0) };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            panel.Controls.Add(buttons);
            AcceptButton = ok;
            CancelButton = cancel;

            // Центриране на панела.
            var host = new WF.TableLayoutPanel { Dock = WF.DockStyle.Fill, ColumnCount = 1, RowCount = 1, BackColor = BackColor };
            host.ColumnStyles.Add(new WF.ColumnStyle(WF.SizeType.Percent, 100));
            host.RowStyles.Add(new WF.RowStyle(WF.SizeType.Percent, 100));
            host.Controls.Add(panel, 0, 0);
            Controls.Add(host);

            Shown += (_, _) => { Activate(); _pw.Focus(); _timer.Start(); };
            _timer.Tick += (_, _) => { _timer.Stop(); Close(); };
            FormClosed += (_, _) => { _timer.Stop(); _timer.Dispose(); };
        }

        private void Accept()
        {
            if (_pw.Secret.Length == 0) { _pw.Focus(); return; }
            Result = new Result(_pw.TakeSecret(), _hidden?.TakeSecret());
            DialogResult = WF.DialogResult.OK;
        }
    }

    /// <summary>
    /// Поле за парола, което НЕ държи паролата като текст: всяка буква отива направо в SecureString, а в полето
    /// се виждат само точки (като SecureTextBoxEx на KeePass). Само добавяне в края и изтриване от края;
    /// поставяне (Ctrl+V) – буква по буква, после клипбордът се изчиства.
    /// </summary>
    private sealed class SecureTextBox : WF.TextBox
    {
        public SecureString Secret { get; private set; } = new();

        public SecureTextBox()
        {
            ShortcutsEnabled = false; // без вградените копиране/изрязване и контекстно меню
            Font = new Font("Segoe UI", 14f);
            BackColor = Color.FromArgb(0x24, 0x2A, 0x36);
            ForeColor = Color.White;
            BorderStyle = WF.BorderStyle.FixedSingle;
            ImeMode = WF.ImeMode.Disable;
        }

        /// <summary>Предава паролата (само за четене) и започва празна.</summary>
        public SecureString TakeSecret()
        {
            var s = Secret; s.MakeReadOnly();
            Secret = new SecureString();
            Text = "";
            return s;
        }

        protected override void OnKeyDown(WF.KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == WF.Keys.V)
            {
                try
                {
                    if (WF.Clipboard.ContainsText())
                    {
                        foreach (char c in WF.Clipboard.GetText()) if (!char.IsControl(c)) Secret.AppendChar(c);
                        WF.Clipboard.Clear();
                    }
                }
                catch { }
                Refresh();
                e.SuppressKeyPress = e.Handled = true;
                return;
            }
            // Курсорът винаги е в края: стрелки, Home, Delete и т.н. не местят/трият в средата.
            if (e.KeyCode is WF.Keys.Left or WF.Keys.Right or WF.Keys.Home or WF.Keys.End or WF.Keys.Delete or WF.Keys.Up or WF.Keys.Down)
            {
                e.SuppressKeyPress = e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnKeyPress(WF.KeyPressEventArgs e)
        {
            e.Handled = true;
            if (e.KeyChar == '\b') { if (Secret.Length > 0) Secret.RemoveAt(Secret.Length - 1); }
            else if (!char.IsControl(e.KeyChar)) Secret.AppendChar(e.KeyChar);
            Refresh();
        }

        // Мишката не може да маркира/мести курсора в средата.
        protected override void OnMouseUp(WF.MouseEventArgs e) { base.OnMouseUp(e); SelectionStart = TextLength; SelectionLength = 0; }

        private new void Refresh()
        {
            Text = new string('●', Secret.Length);
            SelectionStart = TextLength;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Secret.Dispose();
            base.Dispose(disposing);
        }
    }

    private const uint GenericAll = 0x10000000;
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr devmode, uint flags, uint access, IntPtr sa);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SwitchDesktop(IntPtr desk);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetThreadDesktop(IntPtr desk);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr GetThreadDesktop(uint threadId);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseDesktop(IntPtr desk);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
