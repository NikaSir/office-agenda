using Forms = System.Windows.Forms;

internal static partial class Program
{
    private static void CheckReminderSettings(Forms.Form settings, Forms.TabPage page, string testMonitor)
    {
        var controls = DescendantControls(page).ToArray();
        var monitor = Field<Forms.ComboBox>("Монитор оповещений");
        var corner = Field<Forms.ComboBox>("Положение оповещений");
        var sound = Field<Forms.ComboBox>("Звук оповещений");
        var first = Field<Forms.NumericUpDown>("Первое напоминание");
        var second = Field<Forms.NumericUpDown>("Второе напоминание");
        var last = Field<Forms.Label>("Последнее напоминание");
        var wave = Field<Forms.TextBox>("Файл WAV");
        var browse = controls.OfType<Forms.Button>().Single(button =>
            button.AccessibleName == "Выбрать WAV-файл");
        var listen = controls.OfType<Forms.Button>().Single(button => button.AccessibleName == "Воспроизвести");
        var stop = controls.OfType<Forms.Button>().Single(button => button.AccessibleName == "Остановить");
        Check(listen.Text == "▶" && stop.Text == "■" && !stop.Enabled, "Independent preview controls");
        var events = Field<Forms.ComboBox>("Событие");
        Check(((Forms.TabControl)page.Parent!).TabPages.Cast<Forms.TabPage>().Last() == page, "Alerts must be last");
        events.SelectedIndex = 1;
        Select(sound, "Начало встречи • Office Tools");
        events.SelectedIndex = 0;
        Check(Read<object>("FinalSound").ToString() == "OfficeTools" && Read<object>("Sound").ToString() == "Silent", "Independent final preset");

        Check(monitor.Visible && corner.Visible && sound.Visible && monitor.Text == "Основной монитор" &&
            corner.Text == "Нижний правый угол" && corner.Items.Count == 4 && sound.Text == "Без звука",
            "Alerts default to the primary monitor, lower-right corner, and silence");
        Check(first.Visible && second.Visible && last.Visible && first.Value == 15 && second.Value == 5 &&
            first.Maximum == 1440 && last.Text == "1 мин" && !last.TabStop &&
            Read<int>("FirstMinutes") == 15 && Read<int>("SecondMinutes") == 5,
            "Alerts offer 15- and 5-minute editable phases and a fixed one-minute final phase");
        Check(!wave.Enabled && wave.ReadOnly && !browse.Enabled && !listen.Enabled && Read<object>("Sound").ToString() == "Silent",
            "Silent alerts disable audio preview and WAV controls");

        Select(sound, "Напоминание Windows");
        Check(!wave.Enabled && !browse.Enabled && Read<object>("Sound").ToString() == "Windows",
            "System sound keeps the WAV controls disabled");

        Select(sound, "Свой WAV-файл");
        Check(!listen.Enabled && wave.Enabled && browse.Enabled && Read<object>("Sound").ToString() == "WaveFile",
            "Custom WAV enables the file controls");
        settings.AcceptButton!.PerformClick();
        Check(SettingsStayOpenWithError("Выберите файл WAV для звука оповещения."),
            "Saving a custom WAV selection without a file keeps the settings dialog open");

        Select(monitor, "Проверочный монитор");
        Select(corner, "Верхний левый угол");
        const string wavePath = @"C:\AgendaChecks\meeting-reminder.wav";
        wave.Text = wavePath;
        Check(!listen.Enabled && !stop.Enabled, "Missing WAV cannot be previewed");
        events.SelectedIndex = 1;
        Check(sound.Text == "Начало встречи • Office Tools" && !wave.Visible, "Final preset must retain its own draft");
        events.SelectedIndex = 0;
        Check(wave.Visible && wave.Text == wavePath && sound.Text == "Свой WAV-файл", "Preliminary WAV draft must survive switching");
        first.Value = 45;
        second.Value = 12;
        Check(Read<string>("MonitorDeviceName") == testMonitor && Read<object>("Corner").ToString() == "TopLeft" &&
            Read<int>("FirstMinutes") == 45 && Read<int>("SecondMinutes") == 12 && Read<string>("WavePath") == wavePath,
            "The draft retains the chosen display, corner, WAV file, and both intervals");

        Select(sound, "Без звука");
        first.Value = 5;
        second.Value = 5;
        settings.AcceptButton!.PerformClick();
        Check(SettingsStayOpenWithError("Первое напоминание должно быть раньше второго."),
            "Saving equal reminder intervals keeps the settings dialog open");

        bool SettingsStayOpenWithError(string text) => settings.Visible && settings.DialogResult == Forms.DialogResult.None &&
            controls.OfType<Forms.Label>().Any(label => label.Visible && label.Text == text);

        T Field<T>(string name) where T : Forms.Control =>
            controls.OfType<T>().Single(control => control.AccessibleName == name);

        T Read<T>(string property)
        {
            var preferences = settings.GetType().GetProperty("Preferences")!.GetValue(settings)!;
            var reminders = preferences.GetType().GetProperty("Reminders")!.GetValue(preferences)!;
            return (T)reminders.GetType().GetProperty(property)!.GetValue(reminders)!;
        }

        static void Select(Forms.ComboBox input, string label) =>
            input.SelectedItem = input.Items.Cast<object>().Single(item => item.ToString() == label);
    }
}
