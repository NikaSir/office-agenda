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
    private static SettingsChoice SoundChoice() => Choice(
        ("Без звука", AgendaReminderSound.Silent),
        ("Системный звук Windows", AgendaReminderSound.Windows),
        ("Office Tools", AgendaReminderSound.OfficeTools),
        ("Свой WAV", AgendaReminderSound.WaveFile));
    private readonly SettingsChoice _reminderSound = SoundChoice(), _finalSound = SoundChoice();
    private readonly OfficeSoundPreview _soundPreview = new();
    private Forms.Button? _previewOwner;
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
    private readonly Forms.TextBox _finalWave = new() { AccessibleName = "Файл WAV последнего напоминания", ReadOnly = true, Anchor = Forms.AnchorStyles.Left | Forms.AnchorStyles.Right };
    private readonly SettingsButton _reminderBrowse = new("Обзор…", SettingsButtonKind.Neutral, 88),
        _finalBrowse = new("Обзор…", SettingsButtonKind.Neutral, 88);
    private readonly SettingsButton _reminderListen = new("▶", SettingsButtonKind.Neutral, 36),
        _reminderStop = new("■", SettingsButtonKind.Neutral, 36),
        _finalListen = new("▶", SettingsButtonKind.Neutral, 36),
        _finalStop = new("■", SettingsButtonKind.Neutral, 36);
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

        _finalSound.AccessibleName = "Звук последнего оповещения";
        _reminderBrowse.AccessibleName = "Выбрать WAV предварительного оповещения";
        _finalBrowse.AccessibleName = "Выбрать WAV последнего оповещения";
        _reminderListen.AccessibleName = "Воспроизвести предварительное оповещение";
        _finalListen.AccessibleName = "Воспроизвести последнее оповещение";
        _reminderStop.AccessibleName = "Остановить предварительное оповещение";
        _finalStop.AccessibleName = "Остановить последнее оповещение";
        var tips = new Forms.ToolTip();
        foreach (var button in new[] { _reminderListen, _finalListen }) tips.SetToolTip(button, "Воспроизвести");
        foreach (var button in new[] { _reminderStop, _finalStop }) tips.SetToolTip(button, "Остановить");
        var page = MakeTab("Оповещения",
            ("Размещение", [("Монитор", _reminderMonitor), ("Угол экрана", _reminderCorner)]),
            ("За сколько напоминать", [("Первое напоминание", Inline(_reminderFirst, InlineLabel("мин"))),
                ("Второе напоминание", Inline(_reminderSecond, InlineLabel("мин"))),
                ("Последнее напоминание", _reminderLast)]),
            ("Предварительное оповещение", [("Сигнал", SoundRow(_reminderSound, _reminderListen, _reminderStop)), ("Файл WAV", SoundRow(_reminderWave, _reminderBrowse))]),
            ("Последнее оповещение", [("Сигнал", SoundRow(_finalSound, _finalListen, _finalStop)), ("Файл WAV", SoundRow(_finalWave, _finalBrowse))]));
        page.Controls.Add(_reminderError);
        page.Disposed += (_, _) => tips.Dispose();
        _reminderWave.TextChanged += (_, _) => { _soundPreview.Stop(); UpdateReminderSoundControls(); };
        _finalWave.TextChanged += (_, _) => { _soundPreview.Stop(); UpdateReminderSoundControls(); };
        _reminderSound.SelectedIndexChanged += (_, _) => { _soundPreview.Stop(); UpdateReminderSoundControls(); };
        _finalSound.SelectedIndexChanged += (_, _) => { _soundPreview.Stop(); UpdateReminderSoundControls(); };
        _reminderFirst.ValueChanged += (_, _) => _reminderError.Visible = false;
        _reminderSecond.ValueChanged += (_, _) => _reminderError.Visible = false;
        _reminderBrowse.Click += (_, _) => BrowseReminderWave(_reminderWave);
        _finalBrowse.Click += (_, _) => BrowseReminderWave(_finalWave);
        _reminderListen.Click += (_, _) => PreviewSound(false);
        _finalListen.Click += (_, _) => PreviewSound(true);
        _reminderStop.Click += (_, _) => _soundPreview.Stop();
        _finalStop.Click += (_, _) => _soundPreview.Stop();
        _soundPreview.Changed += UpdatePreviewButtons;
        _tabs.SelectedIndexChanged += (_, _) => { if (_tabs.SelectedTab != page) _soundPreview.Stop(); };
        FormClosed += (_, _) => _soundPreview.Stop();
        return page;
    }

    private static Forms.TableLayoutPanel SoundRow(Forms.Control input, params Forms.Control[] buttons)
    {
        var table = new Forms.TableLayoutPanel { Dock = Forms.DockStyle.Fill, AutoSize = true, AutoSizeMode = Forms.AutoSizeMode.GrowAndShrink, ColumnCount = buttons.Length + 1, RowCount = 1 };
        table.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Percent,100));
        input.Dock = Forms.DockStyle.Fill;
        table.Controls.Add(input,0,0);
        for (int i = 0; i < buttons.Length; i++)
        {
            table.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.AutoSize));
            table.Controls.Add(buttons[i],i+1,0);
        }
        return table;
    }

    private void LoadReminders(AgendaReminderPreferences reminders)
    {
        reminders = reminders.Normalize();
        Select(_reminderMonitor, reminders.MonitorDeviceName, StringComparer.OrdinalIgnoreCase);
        Select(_reminderCorner, reminders.Corner);
        Select(_reminderSound, reminders.Sound);
        Select(_finalSound, reminders.EffectiveFinalSound);
        _reminderFirst.Value = reminders.FirstMinutes;
        _reminderSecond.Value = reminders.SecondMinutes;
        _reminderWave.Text = reminders.WavePath ?? string.Empty;
        _finalWave.Text = reminders.EffectiveFinalWavePath ?? string.Empty;
        UpdateReminderSoundControls();
    }

    private AgendaReminderPreferences ReadReminders() => new((int)_reminderFirst.Value, (int)_reminderSecond.Value,
        Selected<string?>(_reminderMonitor), Selected<AgendaReminderCorner>(_reminderCorner),
        Selected<AgendaReminderSound>(_reminderSound), _reminderWave.Text.Length == 0 ? null : _reminderWave.Text,
        Selected<AgendaReminderSound>(_finalSound), _finalWave.Text.Length == 0 ? null : _finalWave.Text);

    private void UpdatePreviewButtons()
    {
        _reminderStop.Enabled = _soundPreview.Active && ReferenceEquals(_previewOwner, _reminderListen);
        _finalStop.Enabled = _soundPreview.Active && ReferenceEquals(_previewOwner, _finalListen);
    }

    private void UpdateReminderSoundControls()
    {
        if (_reminderSound.SelectedIndex < 0 || _finalSound.SelectedIndex < 0) return;
        var selected = Selected<AgendaReminderSound>(_reminderSound);
        var final = Selected<AgendaReminderSound>(_finalSound);
        _reminderBrowse.Enabled = _reminderWave.Enabled = selected == AgendaReminderSound.WaveFile;
        _finalBrowse.Enabled = _finalWave.Enabled = final == AgendaReminderSound.WaveFile;
        _reminderListen.Enabled = PreviewPath(false) != null;
        _finalListen.Enabled = PreviewPath(true) != null;
        _reminderError.Visible = false;
        UpdatePreviewButtons();
    }

    private string? PreviewPath(bool final)
    {
        static string? Local(string? path) =>
            AgendaReminderPlayback.IsWavePath(path) && !path!.StartsWith(@"\\", StringComparison.Ordinal) &&
            System.IO.File.Exists(path) ? path : null;
        return Selected<AgendaReminderSound>(final ? _finalSound : _reminderSound) switch
        {
            AgendaReminderSound.OfficeTools => Local(AgendaReminderPlayback.PresetPath(final)),
            AgendaReminderSound.WaveFile => Local(final ? _finalWave.Text : _reminderWave.Text),
            AgendaReminderSound.Windows => Local(OfficeSoundPreview.WindowsWave("Notification.Reminder")) ??
                Local(OfficeSoundPreview.WindowsWave("SystemAsterisk")),
            _ => null
        };
    }

    private void PreviewSound(bool final)
    {
        _soundPreview.Stop();
        _previewOwner = final ? _finalListen : _reminderListen;
        var path = PreviewPath(final);
        _reminderError.Visible = false;
        if (!_soundPreview.Play(path)) ShowReminderError("Не удалось воспроизвести выбранный звук.");
    }

    private void BrowseReminderWave(Forms.TextBox wave)
    {
        _soundPreview.Stop();
        using var picker = new Forms.OpenFileDialog
        {
            Title = "Выбрать звук оповещения",
            Filter = "Звуковые файлы WAV (*.wav)|*.wav",
            CheckFileExists = true,
            RestoreDirectory = true,
            FileName = wave.Text,
            InitialDirectory = System.IO.Path.GetDirectoryName(AgendaReminderPlayback.PresetPath(false)) ?? ""
        };
        if (picker.ShowDialog(this) == Forms.DialogResult.OK)
        {
            wave.Text = picker.FileName;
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
        if (reminders.EffectiveFinalSound == AgendaReminderSound.WaveFile && !AgendaReminderPlayback.IsWavePath(reminders.EffectiveFinalWavePath))
        {
            ShowReminderError("Выберите файл WAV для последнего оповещения.", _finalBrowse);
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
