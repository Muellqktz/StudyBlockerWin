using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.Core;

namespace StudyBlocker;

public partial class Form1 : Form
{
    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private const int HOTKEY_ID_1 = 9000;
    private const int HOTKEY_ID_2 = 9001;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint VK_X = 0x58;    // Первая комбинация: Ctrl + Alt + Shift + X
    private const uint VK_BACK = 0x08; // Вторая комбинация: Ctrl + Alt + Backspace

    private const string AppName = "StudyBlocker";

    private int _freeTimeDuration = 5400;
    private int _studyTimeDuration = 9000;

    private int _secondsLeft;
    private bool _isStudyMode;
    private bool _webViewAvailable = true;
    private System.Windows.Forms.Timer _timer;
    private PrivateFontCollection _fontCollection = new PrivateFontCollection();
    
    // Элементы режима учёбы
    private Panel _topPanel;
    private Label _studyStatusLabel;
    private WebView2 _webView;
    private Panel _fallbackPanel;

    // Элементы экрана свободного времени
    private Panel _freeTimePanel;
    private Form _overlayForm;
    private Label _overlayLabel;
    private Label _freeTitleLabel;
    private Label _freeTimerLabel;
    private Panel _progressBg;
    private Panel _progressFill;
    private PictureBox _mascotBox;
    private Label _speechBubble;
    private Random _random = new Random();

    private readonly string[] _catPhrases = 
    {
        "Мяу! Отдыхай с умом — скоро снова штурмуем РИКЗ! 🐾",
        "Я поправил очки и слежу за временем. Наслаждайся перерывом!",
        "100 баллов на ЦТ и ЦЭ сами себя не наберут, но перерыв — это святое.",
        "Не забудь попить водички и размять спину перед тестами!",
        "Погладила кота — плюс 5 баллов к удаче на экзамене! 🧡",
        "Кликай сколько угодно, часики всё равно тикают 😉",
        "Не забудь записать новый результат пробника в трекер баллов! 📊"
    };
    
    private readonly string[] _allowedDomains = 
    {
        "rikc.by",
        "turboct.by",
        "skillspace.ru",
        "sdamgia.ru"
    };

    private readonly string[] _blockedProcesses = 
    {
        "cmd", "powershell", "pwsh", "wt", "windowsterminal",
        "taskmgr", "procexp", "procexp64", "processhacker", "regedit",
        "chrome", "msedge", "opera", "firefox", "yandex", "brave",
        "steam", "epicgameslauncher", "discord", "telegram", "robloxplayerbeta"
    };

    private readonly string _savePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), 
        "StudyBlockerState.txt");

    private readonly string _scoresPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), 
        "StudyBlockerScores.txt");

    public Form1()
    {
        Application.ThreadException += (s, e) => { };
        AppDomain.CurrentDomain.UnhandledException += (s, e) => { };

        LoadEmbeddedFont();
        SetupUI();
        InitializeWebViewSafe();
        LoadOrConfigureState();
        SetAutoStart(true);
        StartTimer();
    }

    private void LoadEmbeddedFont()
    {
        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            string? resName = assembly.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("font.ttf", StringComparison.OrdinalIgnoreCase));

            if (resName != null)
            {
                using Stream? stream = assembly.GetManifestResourceStream(resName);
                if (stream != null)
                {
                    byte[] fontData = new byte[stream.Length];
                    stream.Read(fontData, 0, fontData.Length);
                    IntPtr fontPtr = Marshal.AllocCoTaskMem(fontData.Length);
                    Marshal.Copy(fontData, 0, fontPtr, fontData.Length);
                    _fontCollection.AddMemoryFont(fontPtr, fontData.Length);
                    Marshal.FreeCoTaskMem(fontPtr);
                }
            }
        }
        catch { }
    }

    private Font GetAppFont(float size, FontStyle style = FontStyle.Regular)
    {
        if (_fontCollection.Families.Length > 0)
        {
            return new Font(_fontCollection.Families[0], size, style);
        }
        return new Font("Roboto Slab", size, style);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UnregisterHotKey(this.Handle, HOTKEY_ID_1);
        UnregisterHotKey(this.Handle, HOTKEY_ID_2);

        RegisterHotKey(this.Handle, HOTKEY_ID_1, MOD_CONTROL | MOD_ALT | MOD_SHIFT, VK_X);
        RegisterHotKey(this.Handle, HOTKEY_ID_2, MOD_CONTROL | MOD_ALT, VK_BACK);
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        UnregisterHotKey(this.Handle, HOTKEY_ID_1);
        UnregisterHotKey(this.Handle, HOTKEY_ID_2);
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_HOTKEY = 0x0312;
        if (m.Msg == WM_HOTKEY)
        {
            int id = m.WParam.ToInt32();
            if (id == HOTKEY_ID_1 || id == HOTKEY_ID_2)
            {
                EmergencyExit();
                return;
            }
        }
        base.WndProc(ref m);
    }

    private void EmergencyExit()
    {
        _timer?.Stop();
        _overlayForm?.Hide();
        SetAutoStart(false);
        SetTaskManagerBlocked(false);
        try { if (File.Exists(_savePath)) File.Delete(_savePath); } catch { }

        this.TopMost = false;
        this.FormBorderStyle = FormBorderStyle.Sizable;
        this.WindowState = FormWindowState.Normal;
        UnregisterHotKey(this.Handle, HOTKEY_ID_1);
        UnregisterHotKey(this.Handle, HOTKEY_ID_2);
        Environment.Exit(0);
    }

    private void SetAutoStart(bool enable)
    {
        string exePath = Application.ExecutablePath;

        try
        {
            string startupFolder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            string batPath = Path.Combine(startupFolder, "StudyBlockerStart.bat");
            if (File.Exists(batPath)) File.Delete(batPath);
        }
        catch { }

        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (key != null)
            {
                if (enable) key.SetValue(AppName, $"\"{exePath}\"");
                else key.DeleteValue(AppName, false);
            }
        }
        catch { }
    }

    private void SetupUI()
    {
        this.Text = "StudyBlocker • Твой напарник по ЦТ/ЦЭ";
        this.Size = new Size(820, 480);
        this.StartPosition = FormStartPosition.CenterScreen;
        this.Font = GetAppFont(10f);
        this.FormClosing += (s, e) => { e.Cancel = true; };

        try
        {
            this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch { }

        // ================= 1. ВЕРХНЯЯ ПАНЕЛЬ =================
        _topPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 58,
            BackColor = Color.FromArgb(54, 28, 44),
            Visible = false
        };

        _studyStatusLabel = new Label
        {
            Dock = DockStyle.Left,
            Width = 440,
            ForeColor = Color.FromArgb(255, 248, 243),
            Font = GetAppFont(11.5f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(20, 0, 0, 0)
        };

        var btnRikz = CreateNavButton("РИКЗ", "https://rikc.by");
        var btnTurbo = CreateNavButton("Турбо ЦТ", "https://turboct.by");
        var btnSdamGia = CreateNavButton("Решу ЦТ", "https://rus_ct.sdamgia.ru");

        _topPanel.Controls.Add(btnSdamGia);
        _topPanel.Controls.Add(btnTurbo);
        _topPanel.Controls.Add(btnRikz);
        _topPanel.Controls.Add(_studyStatusLabel);

        // ================= 2. ВСТРОЕННЫЙ БРАУЗЕР =================
        _webView = new WebView2
        {
            Dock = DockStyle.Fill,
            Visible = false
        };

        _fallbackPanel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(255, 248, 243),
            Visible = false
        };
        var fallbackLabel = new Label
        {
            Text = "На этом ПК не установлен компонент WebView2.\nУстанови Microsoft Edge WebView2 Runtime для отображения сайтов внутри окна.",
            Dock = DockStyle.Fill,
            Font = GetAppFont(13f, FontStyle.Bold),
            ForeColor = Color.FromArgb(54, 28, 44),
            TextAlign = ContentAlignment.MiddleCenter
        };
        _fallbackPanel.Controls.Add(fallbackLabel);

        // ================= 3. ЭКРАН СВОБОДНОГО ВРЕМЕНИ =================
        _freeTimePanel = new Panel
        {
            Dock = DockStyle.Fill,
            Visible = false
        };
        _freeTimePanel.Paint += (s, e) =>
        {
            using LinearGradientBrush brush = new LinearGradientBrush(
                _freeTimePanel.ClientRectangle,
                Color.FromArgb(252, 166, 122),
                Color.FromArgb(158, 115, 135),
                45F);
            e.Graphics.FillRectangle(brush, _freeTimePanel.ClientRectangle);
        };

        _freeTitleLabel = new Label
        {
            Text = "СВОБОДНОЕ ВРЕМЯ",
            Location = new Point(45, 45),
            Size = new Size(380, 35),
            Font = GetAppFont(13f, FontStyle.Bold),
            ForeColor = Color.FromArgb(74, 42, 62),
            BackColor = Color.Transparent
        };
_freeTimerLabel = new Label
{
Text = "01:30:00",
Location = new Point(40, 85),
Size = new Size(390, 85),
Font = GetAppFont(42f, FontStyle.Bold),
ForeColor = Color.FromArgb(38, 22, 34),
BackColor = Color.Transparent
};
_progressBg = new Panel
{
Location = new Point(45, 185),
Size = new Size(360, 14),
BackColor = Color.FromArgb(220, 185, 180)
};
_progressFill = new Panel
{
Location = new Point(0, 0),
Size = new Size(360, 14),
BackColor = Color.FromArgb(92, 46, 72)
};
_progressBg.Controls.Add(_progressFill);
var hintLabel = new Label
{
Text = "💡 Нажми на кота, чтобы получить совет",
Location = new Point(45, 212),
Size = new Size(360, 28),
Font = GetAppFont(9.5f, FontStyle.Italic),
ForeColor = Color.FromArgb(60, 38, 52),
BackColor = Color.Transparent
};
// Кнопка открытия трекера пробных баллов с графиком
Color btnNormal = Color.FromArgb(92, 46, 72);
Color btnHover = Color.FromArgb(122, 62, 95);
var btnScoresTracker = new Button
{
Text = "📊 Мои баллы и график до цели",
Location = new Point(45, 260),
Size = new Size(360, 48),
FlatStyle = FlatStyle.Flat,
BackColor = btnNormal,
ForeColor = Color.FromArgb(255, 248, 243),
Font = GetAppFont(10.5f, FontStyle.Bold),
Cursor = Cursors.Hand
};
btnScoresTracker.FlatAppearance.BorderSize = 0;
btnScoresTracker.MouseEnter += (s, e) => btnScoresTracker.BackColor = btnHover;
btnScoresTracker.MouseLeave += (s, e) => btnScoresTracker.BackColor = btnNormal;
btnScoresTracker.Click += (s, e) => ShowScoresTrackerDialog();
_speechBubble = new Label
{
Text = _catPhrases[0],
Location = new Point(445, 38),
Size = new Size(320, 100),
BackColor = Color.FromArgb(255, 248, 243),
ForeColor = Color.FromArgb(38, 22, 34),
Font = GetAppFont(10f, FontStyle.Regular),
TextAlign = ContentAlignment.MiddleCenter,
Padding = new Padding(12),
BorderStyle = BorderStyle.FixedSingle
};
_mascotBox = new PictureBox
{
Location = new Point(485, 145),
Size = new Size(240, 240),
SizeMode = PictureBoxSizeMode.Zoom,
BackColor = Color.Transparent,
Cursor = Cursors.Hand
};
LoadEmbeddedMascot();
_mascotBox.Click += (s, e) =>
{
string nextPhrase;
do
{
nextPhrase = _catPhrases[_random.Next(_catPhrases.Length)];
} while (nextPhrase == _speechBubble.Text && _catPhrases.Length > 1);
_speechBubble.Text = nextPhrase;
};
_freeTimePanel.Controls.Add(_freeTitleLabel);
_freeTimePanel.Controls.Add(_freeTimerLabel);
_freeTimePanel.Controls.Add(_progressBg);
_freeTimePanel.Controls.Add(hintLabel);
_freeTimePanel.Controls.Add(btnScoresTracker);
_freeTimePanel.Controls.Add(_speechBubble);
_freeTimePanel.Controls.Add(_mascotBox);
this.Controls.Add(_webView);
this.Controls.Add(_fallbackPanel);
this.Controls.Add(_topPanel);
this.Controls.Add(_freeTimePanel);

SetupOverlayWidget();
}

        private void SetupOverlayWidget()
    {
        _overlayForm = new Form
        {
            FormBorderStyle = FormBorderStyle.None,
            ShowInTaskbar = false,
            TopMost = true,
            StartPosition = FormStartPosition.Manual,
            Size = new Size(175, 36),
            BackColor = Color.FromArgb(54, 28, 44),
            Opacity = 0.90
        };

        // Размещаем строго по центру вверху экрана
        Rectangle screen = Screen.PrimaryScreen!.WorkingArea;
        int centerX = screen.Left + (screen.Width - _overlayForm.Width) / 2;
        _overlayForm.Location = new Point(centerX, screen.Top + 6);

        _overlayLabel = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = Color.FromArgb(255, 248, 243),
            Font = GetAppFont(10.5f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter,
            Text = "🐾 01:30:00",
            Cursor = Cursors.Hand
        };

        _overlayLabel.Click += (s, e) =>
        {
            this.WindowState = FormWindowState.Normal;
            this.Activate();
        };

        _overlayForm.Controls.Add(_overlayLabel);
    }

    
// ================= ОКНО ТРЕКЕРА ПРОБНЫХ БАЛЛОВ С ГРАФИКОМ =================
private class ScoreEntry
{
public string Subject { get; set; } = "";
public int Score { get; set; }
public string Date { get; set; } = "";
}
private List<ScoreEntry> LoadScores()
{
    var list = new List<ScoreEntry>();
    try
    {
        if (File.Exists(_scoresPath))
        {
            foreach (var line in File.ReadAllLines(_scoresPath))
            {
                var p = line.Split('|');
                if (p.Length == 3 && int.TryParse(p[1], out int sc))
                {
                    list.Add(new ScoreEntry { Subject = p[0], Score = sc, Date = p[2] });
                }
            }
        }
    }
    catch { }
    return list;
}

private void SaveScores(List<ScoreEntry> scores)
{
try
{
var lines = scores.Select(s => $"{s.Subject}|{s.Score}|{s.Date}");
File.WriteAllLines(_scoresPath, lines);
}
catch { }
}
private void ShowScoresTrackerDialog()
{
var allScores = LoadScores();
var targets = new Dictionary<string, int>
{
{ "Русский язык", 85 },
{ "Математика", 85 },
{ "Физика", 80 },
{ "Белорусский язык", 85 },
{ "Английский язык", 85 }
};
using Form trackerForm = new Form
{
Text = "Трекер пробников ЦТ/ЦЭ • Путь к цели",
Size = new Size(760, 520),
StartPosition = FormStartPosition.CenterParent,
FormBorderStyle = FormBorderStyle.FixedDialog,
MaximizeBox = false,
MinimizeBox = false,
Font = GetAppFont(10f)
};
try { trackerForm.Icon = this.Icon; } catch { }
trackerForm.Paint += (s, e) =>
{
using LinearGradientBrush brush = new LinearGradientBrush(
trackerForm.ClientRectangle,
Color.FromArgb(252, 166, 122),
Color.FromArgb(158, 115, 135),
45F);
e.Graphics.FillRectangle(brush, trackerForm.ClientRectangle);
};
var lblTitle = new Label
{
Text = "ПРОГРЕСС ПРОБНЫХ ТЕСТОВ (ЦТ / ЦЭ)",
Location = new Point(25, 18),
Size = new Size(500, 30),
Font = GetAppFont(13f, FontStyle.Bold),
ForeColor = Color.FromArgb(38, 22, 34),
BackColor = Color.Transparent
};
var cmbSubject = new ComboBox
{
Location = new Point(25, 60),
Width = 190,
DropDownStyle = ComboBoxStyle.DropDownList,
BackColor = Color.FromArgb(255, 248, 243),
ForeColor = Color.FromArgb(38, 22, 34),
Font = GetAppFont(10f, FontStyle.Bold)
};
cmbSubject.Items.AddRange(targets.Keys.ToArray());
cmbSubject.SelectedIndex = 0;
var lblScore = new Label
{
Text = "Балл:",
Location = new Point(225, 63),
Width = 50,
ForeColor = Color.FromArgb(38, 22, 34),
BackColor = Color.Transparent
};
var numScore = new NumericUpDown
{
Location = new Point(275, 60),
Width = 65,
Minimum = 0,
Maximum = 100,
Value = 70,
BackColor = Color.FromArgb(255, 248, 243),
ForeColor = Color.FromArgb(38, 22, 34),
Font = GetAppFont(10f, FontStyle.Bold)
};
var lblTarget = new Label
{
Text = "Цель:",
Location = new Point(350, 63),
Width = 50,
ForeColor = Color.FromArgb(38, 22, 34),
BackColor = Color.Transparent
};
var numTarget = new NumericUpDown
{
Location = new Point(400, 60),
Width = 65,
Minimum = 1,
Maximum = 100,
Value = 85,
BackColor = Color.FromArgb(255, 248, 243),
ForeColor = Color.FromArgb(38, 22, 34),
Font = GetAppFont(10f, FontStyle.Bold)
};
Color btnNormal = Color.FromArgb(92, 46, 72);
Color btnHover = Color.FromArgb(122, 62, 95);
var btnAdd = new Button
{
Text = "+ Добавить",
Location = new Point(480, 57),
Size = new Size(125, 34),
FlatStyle = FlatStyle.Flat,
BackColor = btnNormal,
ForeColor = Color.FromArgb(255, 248, 243),
Font = GetAppFont(9.5f, FontStyle.Bold),
Cursor = Cursors.Hand
};
btnAdd.FlatAppearance.BorderSize = 0;
btnAdd.MouseEnter += (s, e) => btnAdd.BackColor = btnHover;
btnAdd.MouseLeave += (s, e) => btnAdd.BackColor = btnNormal;
var btnClearSubj = new Button
{
Text = "Сброс",
Location = new Point(615, 57),
Size = new Size(100, 34),
FlatStyle = FlatStyle.Flat,
BackColor = Color.FromArgb(120, 75, 95),
ForeColor = Color.FromArgb(255, 248, 243),
Font = GetAppFont(9.5f, FontStyle.Regular),
Cursor = Cursors.Hand
};
btnClearSubj.FlatAppearance.BorderSize = 0;
var lblStats = new Label
{
Location = new Point(25, 102),
Size = new Size(690, 28),
Font = GetAppFont(10.5f, FontStyle.Bold),
ForeColor = Color.FromArgb(54, 28, 44),
BackColor = Color.Transparent
};
// Холст для отрисовки графика роста баллов
var chartPanel = new Panel
{
Location = new Point(25, 138),
Size = new Size(690, 320),
BackColor = Color.FromArgb(255, 248, 243),
BorderStyle = BorderStyle.FixedSingle
};
void UpdateStatsText()
{
string subj = cmbSubject.SelectedItem?.ToString() ?? "Русский язык";
var subjScores = allScores.Where(x => x.Subject == subj).ToList();
int targetVal = (int)numTarget.Value;
if (subjScores.Count == 0)
{
lblStats.Text = $"По предмету «{subj}» пока нет записей. Введи свой первый пробник!";
}
else
{
int last = subjScores.Last().Score;
int best = subjScores.Max(x => x.Score);
int diff = targetVal - last;
string diffText = diff <= 0
? "🎉 Цель достигнута! Так держать!"
: $"До цели ({targetVal} б.) осталось: {diff} б.";
lblStats.Text = $"Последний: {last} б.  |  Лучший: {best} б.  |  {diffText}";
}
}
chartPanel.Paint += (s, e) =>
{
Graphics g = e.Graphics;
g.SmoothingMode = SmoothingMode.AntiAlias;
string subj = cmbSubject.SelectedItem?.ToString() ?? "Русский язык";
var subjScores = allScores.Where(x => x.Subject == subj).ToList();
int targetVal = (int)numTarget.Value;
int padLeft = 45, padRight = 25, padTop = 25, padBottom = 40;
int w = chartPanel.Width - padLeft - padRight;
int h = chartPanel.Height - padTop - padBottom;
// Горизонтальная сетка (0, 25, 50, 75, 100 баллов)
using Pen gridPen = new Pen(Color.FromArgb(230, 215, 210), 1);
using Brush axisBrush = new SolidBrush(Color.FromArgb(100, 70, 85));
Font smallFont = GetAppFont(8.5f);
for (int val = 0; val <= 100; val += 25)
{
float y = padTop + h - (val / 100f) * h;
g.DrawLine(gridPen, padLeft, y, padLeft + w, y);
g.DrawString(val.ToString(), smallFont, axisBrush, 10, y - 8);
}
// Пунктирная линия цели
float targetY = padTop + h - (targetVal / 100f) * h;
using Pen targetPen = new Pen(Color.FromArgb(215, 95, 65), 2) { DashStyle = DashStyle.Dash };
g.DrawLine(targetPen, padLeft, targetY, padLeft + w, targetY);
g.DrawString($"Цель: {targetVal}", GetAppFont(8.5f, FontStyle.Bold), new SolidBrush(Color.FromArgb(215, 95, 65)), padLeft + w - 70, targetY - 18);
if (subjScores.Count == 0)
{
g.DrawString("Здесь появится график твоего роста 📈", GetAppFont(11f, FontStyle.Italic), axisBrush, padLeft + w / 2f - 140, padTop + h / 2f - 10);
return;
}
// Вычисляем точки графика
var points = new List<PointF>();
for (int i = 0; i < subjScores.Count; i++)
{
float x = subjScores.Count == 1
? padLeft + w / 2f
: padLeft + (i / (float)(subjScores.Count - 1)) * w;
float y = padTop + h - (subjScores[i].Score / 100f) * h;
points.Add(new PointF(x, y));
}
// Рисуем соединительную линию
if (points.Count > 1)
{
using Pen linePen = new Pen(Color.FromArgb(92, 46, 72), 3);
g.DrawLines(linePen, points.ToArray());
}
// Рисуем точки, баллы и даты
using Brush pointBrush = new SolidBrush(Color.FromArgb(92, 46, 72));
using Brush textBrush = new SolidBrush(Color.FromArgb(38, 22, 34));
Font boldSmall = GetAppFont(9f, FontStyle.Bold);
for (int i = 0; i < points.Count; i++)
{
var pt = points[i];
g.FillEllipse(pointBrush, pt.X - 5, pt.Y - 5, 10, 10);
g.DrawString(subjScores[i].Score.ToString(), boldSmall, textBrush, pt.X - 10, pt.Y - 22);
g.DrawString(subjScores[i].Date, smallFont, axisBrush, pt.X - 18, padTop + h + 8);
}
};
cmbSubject.SelectedIndexChanged += (s, e) =>
{
string subj = cmbSubject.SelectedItem?.ToString() ?? "Русский язык";
if (targets.ContainsKey(subj)) numTarget.Value = targets[subj];
UpdateStatsText();
chartPanel.Invalidate();
};
numTarget.ValueChanged += (s, e) =>
{
string subj = cmbSubject.SelectedItem?.ToString() ?? "Русский язык";
targets[subj] = (int)numTarget.Value;
UpdateStatsText();
chartPanel.Invalidate();
};
btnAdd.Click += (s, e) =>
{
string subj = cmbSubject.SelectedItem?.ToString() ?? "Русский язык";
allScores.Add(new ScoreEntry
{
Subject = subj,
Score = (int)numScore.Value,
Date = DateTime.Now.ToString("dd.MM")
});
SaveScores(allScores);
UpdateStatsText();
chartPanel.Invalidate();
};
btnClearSubj.Click += (s, e) =>
{
string subj = cmbSubject.SelectedItem?.ToString() ?? "Русский язык";
allScores.RemoveAll(x => x.Subject == subj);
SaveScores(allScores);
UpdateStatsText();
chartPanel.Invalidate();
};
UpdateStatsText();
trackerForm.Controls.AddRange(new Control[]
{
lblTitle, cmbSubject, lblScore, numScore, lblTarget, numTarget, btnAdd, btnClearSubj, lblStats, chartPanel
});
trackerForm.ShowDialog(this);
}
private void LoadEmbeddedMascot()
{
try
{
var assembly = Assembly.GetExecutingAssembly();
string? resourceName = assembly.GetManifestResourceNames()
.FirstOrDefault(n => n.EndsWith("mascot.png", StringComparison.OrdinalIgnoreCase));
if (resourceName != null)
{
using Stream? stream = assembly.GetManifestResourceStream(resourceName);
if (stream != null)
{
_mascotBox.Image = Image.FromStream(stream);
}
}
}
catch { }
}
private Button CreateNavButton(string text, string url)
{
Color normalColor = Color.FromArgb(92, 46, 72);
Color hoverColor = Color.FromArgb(122, 62, 95);
var btn = new Button
{
Text = text,
Dock = DockStyle.Right,
Width = 140,
FlatStyle = FlatStyle.Flat,
ForeColor = Color.FromArgb(255, 248, 243),
BackColor = normalColor,
Font = GetAppFont(10f, FontStyle.Bold),
Cursor = Cursors.Hand
};
btn.FlatAppearance.BorderSize = 0;
btn.MouseEnter += (s, e) => btn.BackColor = hoverColor;
btn.MouseLeave += (s, e) => btn.BackColor = normalColor;
btn.Click += (s, e) =>
{
if (_webViewAvailable && _webView.CoreWebView2 != null)
_webView.CoreWebView2.Navigate(url);
};
return btn;
}
private async void InitializeWebViewSafe()
{
try
{
string userDataFolder = Path.Combine(
Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
"StudyBlockerWebView");
var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
await _webView.EnsureCoreWebView2Async(env);
_webView.CoreWebView2.NewWindowRequested += (s, e) =>
{
e.Handled = true;
_webView.CoreWebView2.Navigate(e.Uri);
};
_webView.CoreWebView2.NavigationStarting += (s, e) =>
{
if (Uri.TryCreate(e.Uri, UriKind.Absolute, out Uri? uri))
{
bool isAllowed = _allowedDomains.Any(domain =>
uri.Host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
uri.Host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase));
if (!isAllowed)
{
e.Cancel = true;
}
}
};
_webView.CoreWebView2.Navigate("https://rikc.by");
_webViewAvailable = true;
}
catch
{
_webViewAvailable = false;
if (_isStudyMode)
{
_webView.Visible = false;
_fallbackPanel.Visible = true;
}
}
}
private void LoadOrConfigureState()
{
try
{
if (File.Exists(_savePath))
{
var parts = File.ReadAllText(_savePath).Split('|');
if (parts.Length >= 2 && bool.TryParse(parts[0], out bool mode) && int.TryParse(parts[1], out int sec))
{
if (parts.Length == 4 && int.TryParse(parts[2], out int savedStudy) && int.TryParse(parts[3], out int savedFree))
{
_studyTimeDuration = savedStudy;
_freeTimeDuration = savedFree;
}
_isStudyMode = mode;
_secondsLeft = sec;
ApplyModeUI();
return;
}
}
}
catch { }
ShowSetupDialog();
}
private void ShowSetupDialog()
{
using Form setupForm = new Form
{
Text = "Настройка режима • StudyBlocker",
Size = new Size(460, 415),
StartPosition = FormStartPosition.CenterScreen,
FormBorderStyle = FormBorderStyle.FixedDialog,
MaximizeBox = false,
MinimizeBox = false,
TopMost = true,
Font = GetAppFont(10f)
};
try { setupForm.Icon = this.Icon; } catch { }
setupForm.Paint += (s, e) =>
{
using LinearGradientBrush brush = new LinearGradientBrush(
setupForm.ClientRectangle,
Color.FromArgb(252, 166, 122),
Color.FromArgb(158, 115, 135),
45F);
e.Graphics.FillRectangle(brush, setupForm.ClientRectangle);
};
var headerLabel = new Label
{
Text = "НАСТРОЙКА РАСПИСАНИЯ",
Location = new Point(25, 20),
Size = new Size(400, 32),
Font = GetAppFont(13f, FontStyle.Bold),
ForeColor = Color.FromArgb(38, 22, 34),
BackColor = Color.Transparent
};
var subLabel = new Label
{
Text = "Задай время подготовки к ЦТ/ЦЭ и перерыва:",
Location = new Point(25, 52),
Size = new Size(400, 25),
Font = GetAppFont(9.5f, FontStyle.Regular),
ForeColor = Color.FromArgb(60, 38, 52),
BackColor = Color.Transparent
};
var lblStudy = new Label
{
Text = "📚 Время подготовки:",
Location = new Point(25, 95),
Size = new Size(380, 26),
Font = GetAppFont(10.5f, FontStyle.Bold),
ForeColor = Color.FromArgb(74, 42, 62),
BackColor = Color.Transparent
};
var numStudyHours = new NumericUpDown
{
Location = new Point(25, 125),
Width = 75,
Minimum = 0,
Maximum = 12,
Value = 2,
BackColor = Color.FromArgb(255, 248, 243),
ForeColor = Color.FromArgb(38, 22, 34),
Font = GetAppFont(11f, FontStyle.Bold)
};
var lblSH = new Label { Text = "ч.", Location = new Point(105, 128), Width = 35, ForeColor = Color.FromArgb(38, 22, 34), BackColor = Color.Transparent };
var numStudyMins = new NumericUpDown
{
Location = new Point(150, 125),
Width = 75,
Minimum = 0,
Maximum = 59,
Value = 30,
BackColor = Color.FromArgb(255, 248, 243),
ForeColor = Color.FromArgb(38, 22, 34),
Font = GetAppFont(11f, FontStyle.Bold)
};
var lblSM = new Label { Text = "мин.", Location = new Point(230, 128), Width = 55, ForeColor = Color.FromArgb(38, 22, 34), BackColor = Color.Transparent };
var lblFree = new Label
{
Text = "🎮 Свободное время (отдых):",
Location = new Point(25, 175),
Size = new Size(380, 26),
Font = GetAppFont(10.5f, FontStyle.Bold),
ForeColor = Color.FromArgb(74, 42, 62),
BackColor = Color.Transparent
};
var numFreeHours = new NumericUpDown
{
Location = new Point(25, 205),
Width = 75,
Minimum = 0,
Maximum = 12,
Value = 1,
BackColor = Color.FromArgb(255, 248, 243),
ForeColor = Color.FromArgb(38, 22, 34),
Font = GetAppFont(11f, FontStyle.Bold)
};
var lblFH = new Label { Text = "ч.", Location = new Point(105, 208), Width = 35, ForeColor = Color.FromArgb(38, 22, 34), BackColor = Color.Transparent };
var numFreeMins = new NumericUpDown
{
Location = new Point(150, 205),
Width = 75,
Minimum = 0,
Maximum = 59,
Value = 30,
BackColor = Color.FromArgb(255, 248, 243),
ForeColor = Color.FromArgb(38, 22, 34),
Font = GetAppFont(11f, FontStyle.Bold)
};
var lblFM = new Label { Text = "мин.", Location = new Point(230, 208), Width = 55, ForeColor = Color.FromArgb(38, 22, 34), BackColor = Color.Transparent };
var chkStartWithStudy = new CheckBox
{
Text = "Начать сразу с подготовки к ЦТ/ЦЭ",
Location = new Point(25, 255),
Size = new Size(390, 28),
Checked = true,
Font = GetAppFont(9.5f, FontStyle.Bold),
ForeColor = Color.FromArgb(38, 22, 34),
BackColor = Color.Transparent
};
Color btnNormal = Color.FromArgb(92, 46, 72);
Color btnHover = Color.FromArgb(122, 62, 95);
var btnStart = new Button
{
Text = "Начинаем подготовку! 🚀",
Location = new Point(25, 300),
Size = new Size(395, 48),
FlatStyle = FlatStyle.Flat,
BackColor = btnNormal,
ForeColor = Color.FromArgb(255, 248, 243),
Font = GetAppFont(11f, FontStyle.Bold),
Cursor = Cursors.Hand
};
btnStart.FlatAppearance.BorderSize = 0;
btnStart.MouseEnter += (s, e) => btnStart.BackColor = btnHover;
btnStart.MouseLeave += (s, e) => btnStart.BackColor = btnNormal;
bool startWithStudy = true;
btnStart.Click += (s, e) =>
{
int studySec = (int)numStudyHours.Value * 3600 + (int)numStudyMins.Value * 60;
int freeSec = (int)numFreeHours.Value * 3600 + (int)numFreeMins.Value * 60;
_studyTimeDuration = Math.Max(10, studySec);
_freeTimeDuration = Math.Max(10, freeSec);
startWithStudy = chkStartWithStudy.Checked;
setupForm.DialogResult = DialogResult.OK;
setupForm.Close();
};
setupForm.Controls.AddRange(new Control[]
{
headerLabel, subLabel,
lblStudy, numStudyHours, lblSH, numStudyMins, lblSM,
lblFree, numFreeHours, lblFH, numFreeMins, lblFM,
chkStartWithStudy, btnStart
});
if (setupForm.ShowDialog() != DialogResult.OK)
{
SetAutoStart(false);
SetTaskManagerBlocked(false);
Environment.Exit(0);
return;
}
if (startWithStudy) SwitchToStudyMode();
else SwitchToFreeMode();
}
private void SaveState()
{
try
{
File.WriteAllText(_savePath, $"{_isStudyMode}|{_secondsLeft}|{_studyTimeDuration}|{_freeTimeDuration}");
}
catch { }
}
private void StartTimer()
{
_timer = new System.Windows.Forms.Timer { Interval = 1000 };
_timer.Tick += Timer_Tick;
_timer.Start();
}
private void Timer_Tick(object? sender, EventArgs e)
{
_secondsLeft--;
SaveState();
if (_isStudyMode)
{
KillDistractions();
}
if (_secondsLeft <= 0)
{
if (_isStudyMode) SwitchToFreeMode();
else SwitchToStudyMode();
}
UpdateUIValues();
}
private void KillDistractions()
{
foreach (var procName in _blockedProcesses)
{
foreach (var proc in Process.GetProcessesByName(procName))
{
try { proc.Kill(); } catch { }
}
}
}
private void SetTaskManagerBlocked(bool block)
{
try
{
using RegistryKey key = Registry.CurrentUser.CreateSubKey(
@"Software\Microsoft\Windows\CurrentVersion\Policies\System");
if (block)
key.SetValue("DisableTaskMgr", 1, RegistryValueKind.DWord);
else
key.DeleteValue("DisableTaskMgr", false);
}
catch { }
}
private void SwitchToFreeMode()
{
_isStudyMode = false;
_secondsLeft = _freeTimeDuration;
SetTaskManagerBlocked(false);
ApplyModeUI();
SaveState();
}
private void SwitchToStudyMode()
{
_isStudyMode = true;
_secondsLeft = _studyTimeDuration;
SetTaskManagerBlocked(true);
ApplyModeUI();
SaveState();
}
private void ApplyModeUI()
{
    SetTaskManagerBlocked(_isStudyMode);
    
    if (_isStudyMode)
    {
        _overlayForm?.Hide();
        _freeTimePanel.Visible = false;
        _topPanel.Visible = true;
        _webView.Visible = _webViewAvailable;
        _fallbackPanel.Visible = !_webViewAvailable;

        this.Show();
        this.WindowState = FormWindowState.Maximized;
        this.FormBorderStyle = FormBorderStyle.None;
        this.TopMost = true;
    }
    else
    {
        _topPanel.Visible = false;
        _webView.Visible = false;
        _fallbackPanel.Visible = false;
        _freeTimePanel.Visible = true;
        this.TopMost = false;
        this.FormBorderStyle = FormBorderStyle.FixedSingle;
        this.MaximizeBox = false;
        this.Size = new Size(820, 480);
        this.WindowState = FormWindowState.Normal;
        this.CenterToScreen();
    }
    UpdateUIValues();
}
    private void UpdateUIValues()
    {
        TimeSpan t = TimeSpan.FromSeconds(_secondsLeft);
        string timeStr = $"{t.Hours:D2}:{t.Minutes:D2}:{t.Seconds:D2}";

        if (_isStudyMode)
        {
            _studyStatusLabel.Text = $"📚 Подготовка к ЦТ/ЦЭ • Осталось: {timeStr}";
            _overlayForm?.Hide();
        }
        else
        {
            _freeTimerLabel.Text = timeStr;
            double ratio = Math.Max(0, Math.Min(1.0, (double)_secondsLeft / _freeTimeDuration));
            _progressFill.Width = (int)(_progressBg.Width * ratio);

            if (_overlayForm != null && _overlayLabel != null)
            {
                _overlayLabel.Text = $"🐾 {timeStr}";

                // Показываем виджет ТОЛЬКО если главное окно свёрнуто или открыта другая программа поверх него
                bool isMainWindowFocused = (this.WindowState != FormWindowState.Minimized) && (Form.ActiveForm == this);

                if (isMainWindowFocused)
                {
                    if (_overlayForm.Visible) _overlayForm.Hide();
                }
                else
                {
                    if (!_overlayForm.Visible) _overlayForm.Show();
                }
            }
        }
    }
}