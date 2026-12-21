using System.Drawing;
using Forms = System.Windows.Forms;

namespace OutlookAgenda;

internal sealed partial class AgendaSettingsDialog
{
    private readonly SettingsChoice _reminderMonitor = Choice<string?>(("Основной монитор", null));
    private readonly SettingsChoice _reminderCorner = Choice(
        ("Нижний правый угол", AgendaReminderCorner.BottomRight),
        ("Нижний левый угол", AgendaReminderCorner.BottomLeft),
        ("Верхний правый угол", AgendaReminderCorner.TopRight),
        ("Верхний левый угол", AgendaReminderCorner.TopLeft));
    private readonly SettingsChoice _reminderSound = Choice(
        ("Без звука", AgendaReminderSound.Silent),
        ("Системный звук Windows", AgendaReminderSound.Windows),
        ("Свой WAV", AgendaReminderSound.WaveFile));
    private readonly Forms.NumericUpDown _reminderFirst = Number(3, AgendaReminderPreferences.MaximumMinutes);
    private readonly Forms.NumericUpDown _reminderSecond = Number(2, AgendaReminderPreferences.MaximumMinutes - 1);
    private readonly Forms.Label _reminderLast = new()
    {
        AutoSize = true,
        Text = $"{AgendaReminderPreferences.LastMinutes} мин",
        Anchor = Forms.AnchorStyles.Left
    };
    private readonly Forms.TextBox _reminderWave = new()
    {
        AccessibleName = "Файл WAV",
        ReadOnly = true,
        Anchor = Forms.AnchorStyles.Left | Forms.AnchorStyles.Right
    };
    private readonly SettingsButton _reminderBrowse = new("Обзор…", SettingsButtonKind.Neutral, 88);
    private readonly SettingsButton _reminderListen = new("Прослушать", SettingsButtonKind.Neutral, 108);
    private readonly Forms.Label _reminderError = new()
    {
        Dock = Forms.DockStyle.Bottom,
        AutoSize = true,
        Padding = new Forms.Padding(7, 4, 7, 4),
        ForeColor = LightPalette.Error,
        Visible = false
    };

    private Forms.TabPage MakeRemindersTab(IReadOnlyList<AgendaMonitor> monitors, AgendaReminderPreferences preferences)
    {
        foreach (var monitor in monitors)
            _reminderMonitor.Items.Add(new Option<string?>(monitor.Label, monitor.DeviceName));
        if (preferences.MonitorDeviceName is { } savedDevice && !monitors.Any(monitor =>
            StringComparer.OrdinalIgnoreCase.Equals(monitor.DeviceName, savedDevice)))
        {
            _reminderMonitor.Items.Add(new Option<string?>($"Недоступный монитор ({savedDevice})", savedDevice));
        }

        _reminderMonitor.AccessibleName = "Монитор оповещений";
        _reminderCorner.AccessibleName = "Положение оповещений";
        _reminderSound.AccessibleName = "Звук оповещений";
        _reminderFirst.AccessibleName = "Первое напоминание";
        _reminderSecond.AccessibleName = "Второе напоминание";
        _reminderLast.AccessibleName = "Последнее напоминание";
        _reminderLast.AccessibleDescription = "Всегда за одну минуту до встречи";
        _reminderFirst.AccessibleDescription = _reminderSecond.AccessibleDescription = "Минут до начала встречи";

        var file = new Forms.TableLayoutPanel
        {
            Dock = Forms.DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = Forms.AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1
        };
        file.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Percent, 100));
        file.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.AutoSize));
        _reminderWave.Margin = new Forms.Padding(0, 0, 6, 0);
        _reminderBrowse.Margin = Forms.Padding.Empty;
        file.Controls.Add(_reminderWave, 0, 0);
        file.Controls.Add(_reminderBrowse, 1, 0);

        var page = MakeTab("Оповещения",
            ("Положение", [("Монитор", _reminderMonitor), ("Угол экрана", _reminderCorner)]),
            ("За сколько напоминать", [("Первое напоминание", Inline(_reminderFirst, InlineLabel("мин"))),
                ("Второе напоминание", Inline(_reminderSecond, InlineLabel("мин"))),
                ("Последнее напоминание", _reminderLast)]),
            ("Звук", [("Сигнал", _reminderSound), ("Файл WAV", file), ("", Inline(_reminderListen))]));
        page.Controls.Add(_reminderError);

        _reminderSound.SelectedIndexChanged += (_, _) => UpdateReminderSoundControls();
        _reminderFirst.ValueChanged += (_, _) => _reminderError.Visible = false;
        _reminderSecond.ValueChanged += (_, _) => _reminderError.Visible = false;
        _reminderBrowse.Click += (_, _) => BrowseReminderWave();
        _reminderListen.Click += (_, _) =>
        {
            _reminderError.Visible = false;
            if (!AgendaReminderPlayback.Preview(ReadReminders()))
                ShowReminderError("Не удалось воспроизвести выбранный звук.");
        };
        return page;
    }

    private void LoadReminders(AgendaReminderPreferences reminders)
    {
        reminders = reminders.Normalize();
        Select(_reminderMonitor, reminders.MonitorDeviceName, StringComparer.OrdinalIgnoreCase);
        Select(_reminderCorner, reminders.Corner);
        Select(_reminderSound, reminders.Sound);
        _reminderFirst.Value = reminders.FirstMinutes;
        _reminderSecond.Value = reminders.SecondMinutes;
        _reminderWave.Text = reminders.WavePath ?? string.Empty;
        UpdateReminderSoundControls();
    }

    private AgendaReminderPreferences ReadReminders() => new((int)_reminderFirst.Value, (int)_reminderSecond.Value,
        Selected<string?>(_reminderMonitor), Selected<AgendaReminderCorner>(_reminderCorner),
        Selected<AgendaReminderSound>(_reminderSound), _reminderWave.Text.Length == 0 ? null : _reminderWave.Text);

    private void UpdateReminderSoundControls()
    {
        var selected = Selected<AgendaReminderSound>(_reminderSound);
        _reminderBrowse.Enabled = _reminderWave.Enabled = selected == AgendaReminderSound.WaveFile;
        _reminderListen.Enabled = selected != AgendaReminderSound.Silent;
        _reminderError.Visible = false;
    }

    private void BrowseReminderWave()
    {
        using var picker = new Forms.OpenFileDialog
        {
            Title = "Выбрать звук оповещения",
            Filter = "Звуковые файлы WAV (*.wav)|*.wav",
            CheckFileExists = true,
            RestoreDirectory = true,
            FileName = _reminderWave.Text
        };
        if (picker.ShowDialog(this) == Forms.DialogResult.OK)
        {
            _reminderWave.Text = picker.FileName;
            _reminderError.Visible = false;
        }
    }

    private bool ValidateReminders()
    {
        var reminders = ReadReminders();
        if (!reminders.HasOrderedTimes)
        {
            ShowReminderError("Первое напоминание должно быть раньше второго.", _reminderFirst);
            return false;
        }
        if (reminders.Sound == AgendaReminderSound.WaveFile && !AgendaReminderPlayback.IsWavePath(reminders.WavePath))
        {
            ShowReminderError("Выберите файл WAV для звука оповещения.", _reminderBrowse);
            return false;
        }
        return true;
    }

    private void ShowReminderError(string text, Forms.Control? input = null)
    {
        _tabs.SelectedTab = _reminderTab;
        _reminderError.Text = text;
        _reminderError.Visible = true;
        input?.Select();
    }
}
