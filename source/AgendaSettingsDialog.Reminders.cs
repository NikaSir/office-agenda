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
        ("Новое письмо Windows", AgendaReminderSound.WindowsMail),
        ("Уведомление Windows", AgendaReminderSound.WindowsNotification),
        ("Мгновенное сообщение Windows", AgendaReminderSound.WindowsMessage),
        ("Напоминание Windows", AgendaReminderSound.Windows),
        ("Сведения Windows", AgendaReminderSound.WindowsInfo),
        ("Новое письмо • Office Tools", AgendaReminderSound.NewMail),
        ("Важное письмо • Office Tools", AgendaReminderSound.UrgentMail),
        ("Напоминание • Office Tools", AgendaReminderSound.MeetingReminder),
        ("Начало встречи • Office Tools", AgendaReminderSound.MeetingNow),
        ("Без звука", AgendaReminderSound.Silent),
        ("Свой WAV-файл", AgendaReminderSound.WaveFile));
    private readonly SettingsChoice _reminderSound = SoundChoice();
    private readonly SettingsChoice _soundEvent = Choice(("Предварительное напоминание", 0), ("Последнее напоминание", 1));
    private readonly AgendaReminderSound[] _signals = new AgendaReminderSound[2];
    private readonly string?[] _paths = new string?[2];
    private int _eventIndex;
    private bool _loadingSignal;
    private Forms.Control _waveRow = null!, _waveLabel = null!;
    private readonly OfficeSoundPreview _soundPreview = new();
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
    private readonly SettingsButton _reminderBrowse = new("Обзор…", SettingsButtonKind.Neutral, 94);
    private readonly SettingsButton _reminderListen = new("▶", SettingsButtonKind.Neutral, 44),
        _reminderStop = new("■", SettingsButtonKind.Neutral, 44);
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

        _soundEvent.AccessibleName = "Событие";
        _soundEvent.SelectedIndex = 0;
        _reminderBrowse.AccessibleName = "Выбрать WAV-файл";
        _reminderListen.AccessibleName = "Воспроизвести";
        _reminderStop.AccessibleName = "Остановить";
        foreach (var button in new[] { _reminderListen, _reminderStop, _reminderBrowse })
        {
            button.AutoSize = false;
            button.Size = button.MinimumSize;
            button.Padding = Forms.Padding.Empty;
            button.Margin = new Forms.Padding(6, 0, 0, 0);
        }
        var tips = new Forms.ToolTip();
        tips.SetToolTip(_reminderListen, "Воспроизвести");
        tips.SetToolTip(_reminderStop, "Остановить");
        _waveRow = SoundRow(_reminderWave, _reminderBrowse);
        var page = MakeTab("Оповещения",
            ("Уведомления", [("Событие", _soundEvent),
                ("Сигнал", SoundRow(_reminderSound, _reminderListen, _reminderStop)), ("Файл WAV", _waveRow)]),
            ("За сколько напоминать", [("Первое", Inline(_reminderFirst, InlineLabel("мин"))),
                ("Второе", Inline(_reminderSecond, InlineLabel("мин"))),
                ("Последнее", _reminderLast)]),
            ("Размещение", [("Монитор", _reminderMonitor), ("Угол экрана", _reminderCorner)]));
        var grid = (Forms.TableLayoutPanel)_waveRow.Parent!;
        _waveLabel = grid.GetControlFromPosition(0, grid.GetRow(_waveRow))!;
        page.Controls.Add(_reminderError);
        page.Disposed += (_, _) => tips.Dispose();
        _soundEvent.SelectedIndexChanged += (_, _) => ShowSignal();
        _reminderWave.TextChanged += (_, _) => CaptureSignal();
        _reminderSound.SelectedIndexChanged += (_, _) => CaptureSignal();
        _reminderFirst.ValueChanged += (_, _) => _reminderError.Visible = false;
        _reminderSecond.ValueChanged += (_, _) => _reminderError.Visible = false;
        _reminderBrowse.Click += (_, _) => BrowseReminderWave(_reminderWave);
        _reminderListen.Click += (_, _) => PreviewSound();
        _reminderStop.Click += (_, _) => _soundPreview.Stop();
        _soundPreview.Changed += UpdatePreviewButtons;
        _tabs.SelectedIndexChanged += (_, _) => { if (_tabs.SelectedTab != page) _soundPreview.Stop(); };
        FormClosed += (_, _) => _soundPreview.Stop();
        return page;
    }

    private static Forms.TableLayoutPanel SoundRow(Forms.Control input, params Forms.Control[] buttons)
    {
        var table = new Forms.TableLayoutPanel { Dock = Forms.DockStyle.Fill, AutoSize = true, AutoSizeMode = Forms.AutoSizeMode.GrowAndShrink, ColumnCount = buttons.Length + 1, RowCount = 1 };
        table.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Percent,100));
        input.Margin = Forms.Padding.Empty;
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
        _signals[0] = reminders.Sound == AgendaReminderSound.OfficeTools ? AgendaReminderSound.MeetingReminder : reminders.Sound;
        _signals[1] = reminders.EffectiveFinalSound == AgendaReminderSound.OfficeTools ? AgendaReminderSound.MeetingNow : reminders.EffectiveFinalSound;
        _paths[0] = reminders.WavePath;
        _paths[1] = reminders.EffectiveFinalWavePath;
        _reminderFirst.Value = reminders.FirstMinutes;
        _reminderSecond.Value = reminders.SecondMinutes;
        ShowSignal();
    }

    private void ShowSignal()
    {
        _soundPreview.Stop();
        if (_soundEvent.SelectedIndex < 0) return;
        _eventIndex = _soundEvent.SelectedIndex;
        _loadingSignal = true;
        try
        {
            Select(_reminderSound, _signals[_eventIndex]);
            _reminderWave.Text = _paths[_eventIndex] ?? "";
        }
        finally { _loadingSignal = false; }
        UpdateReminderSoundControls();
    }

    private void CaptureSignal()
    {
        if (_loadingSignal || _reminderSound.SelectedIndex < 0) return;
        _soundPreview.Stop();
        _signals[_eventIndex] = Selected<AgendaReminderSound>(_reminderSound);
        _paths[_eventIndex] = _reminderWave.TextLength == 0 ? null : _reminderWave.Text;
        UpdateReminderSoundControls();
    }

    private AgendaReminderPreferences ReadReminders() => new((int)_reminderFirst.Value, (int)_reminderSecond.Value,
        Selected<string?>(_reminderMonitor), Selected<AgendaReminderCorner>(_reminderCorner),
        _signals[0], _paths[0], _signals[1], _paths[1]);

    private void UpdatePreviewButtons() => _reminderStop.Enabled = _soundPreview.Active;

    private void UpdateReminderSoundControls()
    {
        bool custom = _signals[_eventIndex] == AgendaReminderSound.WaveFile;
        _waveRow.Visible = _waveLabel.Visible = _reminderBrowse.Enabled = _reminderWave.Enabled = custom;
        _reminderListen.Enabled = PreviewPath(_eventIndex == 1) != null;
        _reminderError.Visible = false;
        UpdatePreviewButtons();
    }

    private string? PreviewPath(bool final)
    {
        static string? Local(string? path) =>
            AgendaReminderPlayback.IsWavePath(path) && !path!.StartsWith(@"\\", StringComparison.Ordinal) &&
            System.IO.File.Exists(path) ? path : null;
        var sound = _signals[_eventIndex];
        if (sound == AgendaReminderSound.Silent) return null;
        if (sound == AgendaReminderSound.WaveFile) return Local(_reminderWave.Text);
        if (AgendaReminderPlayback.PresetPath(sound, final) is { } preset) return Local(preset);
        return Local(OfficeSoundPreview.WindowsWave(AgendaReminderPlayback.WindowsAlias(sound))) ??
            Local(OfficeSoundPreview.WindowsWave("SystemAsterisk"));
    }

    private void PreviewSound()
    {
        _soundPreview.Stop();
        var path = PreviewPath(_eventIndex == 1);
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
            _soundEvent.SelectedIndex = 0;
            ShowReminderError("Выберите файл WAV для звука оповещения.", _reminderBrowse);
            return false;
        }
        if (reminders.EffectiveFinalSound == AgendaReminderSound.WaveFile && !AgendaReminderPlayback.IsWavePath(reminders.EffectiveFinalWavePath))
        {
            _soundEvent.SelectedIndex = 1;
            ShowReminderError("Выберите файл WAV для последнего оповещения.", _reminderBrowse);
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
