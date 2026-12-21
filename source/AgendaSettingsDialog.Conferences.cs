using System.Drawing;
using Forms = System.Windows.Forms;

namespace OutlookAgenda;

internal sealed partial class AgendaSettingsDialog
{
    private readonly Forms.TextBox _conferenceInput = new()
    {
        AccessibleName = "Домен или ссылка ВКС",
        Anchor = Forms.AnchorStyles.Left | Forms.AnchorStyles.Right,
        BorderStyle = Forms.BorderStyle.FixedSingle,
        Margin = new Forms.Padding(0, 0, 8, 0)
    };
    private readonly Forms.ListBox _conferenceList = new()
    {
        AccessibleName = "Домены ВКС",
        BorderStyle = Forms.BorderStyle.FixedSingle,
        Dock = Forms.DockStyle.Top,
        HorizontalScrollbar = true,
        IntegralHeight = true
    };
    private readonly Forms.Label _conferenceEmpty = new()
    {
        Text = "Домены не добавлены",
        Dock = Forms.DockStyle.Fill,
        TextAlign = ContentAlignment.TopLeft,
        Padding = new Forms.Padding(0, 5, 0, 0)
    };
    private readonly Forms.Label _conferenceError = new()
    {
        AutoSize = true,
        Visible = false,
        Margin = new Forms.Padding(0, 2, 0, 3)
    };
    private readonly SettingsButton _addConference = new("Добавить", SettingsButtonKind.Neutral, 94);
    private readonly SettingsButton _removeConference = new("Удалить выбранный", SettingsButtonKind.Neutral, 0);

    private Forms.TabPage MakeConferenceTab()
    {
        var editor = new Forms.TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = 1,
            Dock = Forms.DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = Forms.AutoSizeMode.GrowAndShrink,
            Margin = Forms.Padding.Empty
        };
        editor.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Percent, 100));
        editor.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.AutoSize));
        _addConference.Margin = Forms.Padding.Empty;
        editor.Controls.Add(_conferenceInput, 0, 0);
        editor.Controls.Add(_addConference, 1, 0);

        var listArea = new Forms.Panel
        {
            Dock = Forms.DockStyle.Fill,
            Margin = Forms.Padding.Empty,
            TabStop = false
        };
        listArea.Controls.Add(_conferenceList);
        listArea.Controls.Add(_conferenceEmpty);
        listArea.ClientSizeChanged += (_, _) => _conferenceList.Height = listArea.ClientSize.Height;

        var listRow = new Forms.TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = 1,
            Dock = Forms.DockStyle.Fill,
            Margin = new Forms.Padding(0, 8, 0, 0)
        };
        listRow.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Percent, 100));
        listRow.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.AutoSize));
        listRow.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.Percent, 100));
        _removeConference.Margin = new Forms.Padding(8, 0, 0, 0);
        _removeConference.Anchor = Forms.AnchorStyles.Top | Forms.AnchorStyles.Right;
        listRow.Controls.Add(listArea, 0, 0);
        listRow.Controls.Add(_removeConference, 1, 0);

        var content = new Forms.TableLayoutPanel
        {
            ColumnCount = 1,
            RowCount = 5,
            Dock = Forms.DockStyle.Fill,
            MinimumSize = new Size(0, 196),
            Padding = new Forms.Padding(5, 14, 4, 12)
        };
        content.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Percent, 100));
        content.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.AutoSize));
        content.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.AutoSize));
        content.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.AutoSize));
        content.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.AutoSize));
        content.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.Percent, 100));
        content.Controls.Add(new Forms.Label
        {
            Text = "Календарь ищет ссылки на эти домены в описании встречи.",
            AutoSize = true,
            Dock = Forms.DockStyle.Top,
            Margin = new Forms.Padding(0, 0, 0, 10)
        }, 0, 0);
        content.Controls.Add(new Forms.Label
        {
            Text = _conferenceInput.AccessibleName,
            AutoSize = true,
            Margin = new Forms.Padding(0, 0, 0, 3)
        }, 0, 1);
        content.Controls.Add(editor, 0, 2);
        content.Controls.Add(_conferenceError, 0, 3);
        content.Controls.Add(listRow, 0, 4);

        _addConference.Click += (_, _) => TryAddConferenceDomain();
        _removeConference.Click += (_, _) => RemoveConferenceDomain();
        _conferenceInput.TextChanged += (_, _) =>
        {
            _addConference.Enabled = !string.IsNullOrWhiteSpace(_conferenceInput.Text);
            SetConferenceError(null);
        };
        _conferenceList.SelectedIndexChanged += (_, _) => UpdateConferenceList();
        _conferenceList.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Forms.Keys.Delete)
                return;
            e.SuppressKeyPress = true;
            RemoveConferenceDomain();
        };

        var scroll = new Forms.Panel { Dock = Forms.DockStyle.Fill, AutoScroll = true, TabStop = false };
        scroll.Controls.Add(content);
        var page = new Forms.TabPage("ВКС") { Font = _interfaceFont };
        page.Controls.Add(scroll);
        return page;
    }

    protected override bool ProcessDialogKey(Forms.Keys keyData)
    {
        if (keyData != Forms.Keys.Enter || !_conferenceInput.Focused)
            return base.ProcessDialogKey(keyData);

        TryAddConferenceDomain();
        return true;
    }

    private void LoadConferenceDomains(AgendaPreferences preferences)
    {
        _conferenceInput.Clear();
        _addConference.Enabled = false;
        SetConferenceError(null);
        string[] domains = ConferenceDomains.NormalizeAll(preferences.ConferenceDomains);
        _conferenceList.BeginUpdate();
        try
        {
            _conferenceList.Items.Clear();
            _conferenceList.Items.AddRange(domains);
        }
        finally
        {
            _conferenceList.EndUpdate();
        }
        UpdateConferenceList();
    }

    private bool TryAddConferenceDomain()
    {
        var source = _conferenceInput.Text;
        if (string.IsNullOrWhiteSpace(source))
            return true;

        string? domain = ConferenceDomains.Normalize(source);
        if (domain is null)
        {
            SetConferenceError("Введите домен или ссылку с доменом.");
            return false;
        }

        int existing = _conferenceList.FindStringExact(domain);
        if (existing >= 0)
        {
            _conferenceList.SelectedIndex = existing;
            SetConferenceError("Этот домен уже в списке.");
            return false;
        }

        int index = _conferenceList.Items.Add(domain);
        _conferenceInput.Clear();
        _conferenceList.SelectedIndex = index;
        UpdateConferenceList();
        if (_tabs.SelectedTab == _conferenceTab)
            _conferenceInput.Select();
        return true;
    }

    private void RemoveConferenceDomain()
    {
        int index = _conferenceList.SelectedIndex;
        if (index < 0)
            return;

        _conferenceList.Items.RemoveAt(index);
        _conferenceList.SelectedIndex = Math.Min(index, _conferenceList.Items.Count - 1);
        UpdateConferenceList();
        SetConferenceError(null);
        if (_conferenceList.Items.Count == 0)
            _conferenceInput.Select();
    }

    private void UpdateConferenceList()
    {
        bool hasDomains = _conferenceList.Items.Count != 0;
        _conferenceList.Visible = hasDomains;
        _conferenceEmpty.Visible = !hasDomains;
        _removeConference.Enabled = _conferenceList.SelectedIndex >= 0;
    }

    private void SetConferenceError(string? error)
    {
        _conferenceError.Text = error ?? string.Empty;
        _conferenceError.Visible = error is not null;
        _conferenceInput.AccessibleDescription = error;
        if (error is null)
            return;

        _tabs.SelectedTab = _conferenceTab;
        _conferenceInput.Select();
        _conferenceInput.SelectAll();
    }

}
