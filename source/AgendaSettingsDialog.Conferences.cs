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
    private readonly Forms.DataGridView _conferenceList = new()
    {
        AccessibleName = "Домены ВКС",
        BorderStyle = Forms.BorderStyle.FixedSingle,
        Dock = Forms.DockStyle.Fill,
        AutoGenerateColumns = false,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false,
        RowHeadersVisible = false,
        MultiSelect = false,
        SelectionMode = Forms.DataGridViewSelectionMode.FullRowSelect,
        AutoSizeColumnsMode = Forms.DataGridViewAutoSizeColumnsMode.Fill,
        AutoSizeRowsMode = Forms.DataGridViewAutoSizeRowsMode.AllCells,
        EditMode = Forms.DataGridViewEditMode.EditOnKeystrokeOrF2,
        ColumnHeadersHeightSizeMode = Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize,
        EnableHeadersVisualStyles = false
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
    private readonly Forms.Label _trueConfError = new()
    {
        AutoSize = true,
        Visible = false,
        Margin = new Forms.Padding(0, 2, 0, 3)
    };
    private readonly SettingsChoice _preferTrueConf = Choice(("Автоматически", true), ("Браузер", false));
    private readonly SettingsChoice _preferJitsi = Choice(("Автоматически", true), ("Браузер", false));
    private readonly Forms.TextBox _trueConfServer = new() { AccessibleName = "Сервер TrueConf", Dock = Forms.DockStyle.Fill, BorderStyle = Forms.BorderStyle.FixedSingle, Margin = new Forms.Padding(0, 4, 0, 4), MaxLength = 253 };
    private readonly Forms.TextBox _trueConfOrganization = new() { AccessibleName = "Организация TrueConf", Dock = Forms.DockStyle.Fill, BorderStyle = Forms.BorderStyle.FixedSingle, Margin = new Forms.Padding(0, 4, 0, 4), MaxLength = 200 };
    private readonly Forms.ListBox _trueConfServers = new() { AccessibleName = "Серверы TrueConf", Dock = Forms.DockStyle.Fill, BorderStyle = Forms.BorderStyle.FixedSingle, HorizontalScrollbar = true, IntegralHeight = false, MinimumSize = new Size(0, 80), Margin = Forms.Padding.Empty };
    private readonly SettingsButton _newTrueConf = new("Новая запись", SettingsButtonKind.Neutral, 0);
    private readonly SettingsButton _applyTrueConf = new("Добавить", SettingsButtonKind.Neutral, 0);
    private readonly SettingsButton _removeTrueConf = new("Удалить", SettingsButtonKind.Neutral, 0);
    private int _serverIndex = -1;
    private bool _serverUpdating;
    private readonly Forms.CheckBox _trueConfShortLinks = new() { Text = "Короткие ссылки /ID (если ID совпадает)", AutoSize = true, Margin = new Forms.Padding(0, 2, 0, 0) };

    private readonly SettingsButton _addConference = new("Добавить", SettingsButtonKind.Neutral, 94);
    private readonly SettingsButton _removeConference = new("Удалить выбранный", SettingsButtonKind.Neutral, 0);

    private Forms.TabPage MakeConferenceLinksTab()
    {
        _conferenceList.Columns.Add(new Forms.DataGridViewTextBoxColumn
        {
            Name = "Domain", HeaderText = "Домен", ReadOnly = true, FillWeight = 55,
            MinimumWidth = 80, SortMode = Forms.DataGridViewColumnSortMode.NotSortable
        });
        _conferenceList.Columns.Add(new Forms.DataGridViewTextBoxColumn
        {
            Name = "Owner", HeaderText = "Владелец ВКС", FillWeight = 45,
            MinimumWidth = 90, MaxInputLength = 200, SortMode = Forms.DataGridViewColumnSortMode.NotSortable
        });
        _conferenceList.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 1) return;
            var server = FindTrueConfOwner(ConferenceDomainAt(e.RowIndex));
            if (server is not null)
            {
                e.Value = ConferenceDomains.NormalizeOwner(server.Organization);
                e.FormattingApplied = true;
            }
        };
        _conferenceList.EditingControlShowing += (_, e) =>
        {
            e.Control.BackColor = _palette?.Field ?? SystemColors.Window;
            e.Control.ForeColor = _palette?.Text ?? SystemColors.WindowText;
        };
        _conferenceList.CellEndEdit += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == 1)
            {
                var cell = _conferenceList.Rows[e.RowIndex].Cells[1];
                cell.Value = ConferenceDomains.NormalizeOwner(cell.Value as string);
            }
        };
        _conferenceList.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == 1 && !_conferenceList.Rows[e.RowIndex].Cells[1].ReadOnly)
                _conferenceList.BeginEdit(true);
        };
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


        var listRow = new Forms.TableLayoutPanel
        {
            ColumnCount = 1, RowCount = 2,
            Dock = Forms.DockStyle.Fill,
            Margin = new Forms.Padding(0, 8, 0, 0)
        };
        listRow.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Percent, 100));
        listRow.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.Percent, 100));
        listRow.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.AutoSize));
        _removeConference.Margin = new Forms.Padding(0, 6, 0, 0);
        _removeConference.Anchor = Forms.AnchorStyles.Right;
        listRow.Controls.Add(listArea, 0, 0);
        listRow.Controls.Add(_removeConference, 0, 1);

        var content = new Forms.TableLayoutPanel
        {
            ColumnCount = 1,
            RowCount = 5,
            Dock = Forms.DockStyle.Fill,
            MinimumSize = new Size(0, 260),
            Padding = new Forms.Padding(5, 14, 4, 12)
        };
        content.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Percent, 100));
        for (int i = 0; i < 4; i++)
            content.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.AutoSize));
        content.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.Percent, 100));
        content.Controls.Add(new Forms.Label
        {
            Text = "Календарь ищет ссылки на эти домены. Владелец — в подписи ВКС.\nДля серверов TrueConf название задаётся в «Запуск ВКС».",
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
        _conferenceList.SelectionChanged += (_, _) => _removeConference.Enabled = SelectedConferenceIndex >= 0;
        _conferenceList.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Forms.Keys.Delete || _conferenceList.IsCurrentCellInEditMode)
                return;
            e.SuppressKeyPress = true;
            RemoveConferenceDomain();
        };

        return ConferencePage("Ссылки ВКС", content);
    }

    private Forms.TabPage MakeConferenceLaunchTab()
    {
        var content = new Forms.TableLayoutPanel
        {
            ColumnCount = 1, RowCount = 9, MinimumSize = new Size(0, 450),
            Padding = new Forms.Padding(5, 14, 4, 12)
        };
        content.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Percent, 100));
        // The server list is a short configuration list, not the main work area.
        // Leave extra height below the editor instead of stretching it on large windows.
        for (int i = 0; i < 8; i++)
            content.RowStyles.Add(i == 3
                ? new Forms.RowStyle(Forms.SizeType.Absolute, 104)
                : new Forms.RowStyle(Forms.SizeType.AutoSize));
        content.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.Percent, 100));
        var serverEditor = new Forms.TableLayoutPanel { ColumnCount = 2, RowCount = 2, Dock = Forms.DockStyle.Top, AutoSize = true, Margin = new Forms.Padding(0, 8, 0, 0) };
        serverEditor.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.AutoSize));
        serverEditor.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Percent, 100));
        serverEditor.Controls.Add(new Forms.Label { Text = "Организация", AutoSize = true, Anchor = Forms.AnchorStyles.Left, Margin = new Forms.Padding(0, 4, 10, 4) }, 0, 0);
        serverEditor.Controls.Add(_trueConfOrganization, 1, 0);
        serverEditor.Controls.Add(new Forms.Label { Text = "Домен сервера", AutoSize = true, Anchor = Forms.AnchorStyles.Left, Margin = new Forms.Padding(0, 4, 10, 4) }, 0, 1);
        serverEditor.Controls.Add(_trueConfServer, 1, 1);
        // Keep the editable domain list separate from the provider launch policy.
        var providers = new Forms.TableLayoutPanel
        {
            ColumnCount = 3, Dock = Forms.DockStyle.Top, AutoSize = true,
            AutoSizeMode = Forms.AutoSizeMode.GrowAndShrink, Margin = new Forms.Padding(0, 0, 0, 6)
        };
        providers.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.AutoSize));
        providers.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.Percent, 100));
        providers.ColumnStyles.Add(new Forms.ColumnStyle(Forms.SizeType.AutoSize));
        void AddProvider(int row, string label, SettingsChoice? choice, string note)
        {
            providers.RowCount = row + 1;
            providers.RowStyles.Add(new Forms.RowStyle(Forms.SizeType.AutoSize));
            providers.Controls.Add(new Forms.Label { Text = label, AutoSize = true, Anchor = Forms.AnchorStyles.Left, Margin = new Forms.Padding(0, 4, 10, 4) }, 0, row);
            if (choice is not null)
            {
                choice.AccessibleName = "Способ подключения: " + label;
                choice.Margin = new Forms.Padding(0, 4, 8, 4);
                providers.Controls.Add(choice, 1, row);
            }
            else
                providers.Controls.Add(new Forms.Label { Text = "Браузер", AutoSize = true, Anchor = Forms.AnchorStyles.Left }, 1, row);
            providers.Controls.Add(new Forms.Label { Text = note, AutoSize = true, Anchor = Forms.AnchorStyles.Left, Margin = new Forms.Padding(0, 4, 0, 4) }, 2, row);
        }
        AddProvider(0, "TrueConf", _preferTrueConf, MainWindow.HasConferenceHandler("trueconf") ? "Протокол найден" : "Нет протокола");
        AddProvider(1, "Jitsi Meet", _preferJitsi, MainWindow.HasConferenceHandler("jitsi-meet") ? "Протокол найден" : "Нет протокола");
        content.Controls.Add(providers, 0, 0);
        content.Controls.Add(new Forms.Label
        {
            Text = "Браузер: МТС Линк / Webinar, Яндекс Телемост,\nGoogle Meet, iMind.",
            AutoSize = true, Margin = new Forms.Padding(0, 2, 0, 4)
        }, 0, 1);
        content.Controls.Add(new Forms.Label
        {
            Text = "Серверы TrueConf", Font = _headingFont, AutoSize = true,
            Margin = new Forms.Padding(0, 12, 0, 6)
        }, 0, 2);
        content.Controls.Add(_trueConfServers, 0, 3);
        content.Controls.Add(serverEditor, 0, 4);
        content.Controls.Add(_trueConfShortLinks, 0, 5);
        var commands = new Forms.FlowLayoutPanel
        {
            Dock = Forms.DockStyle.Top, AutoSize = true, WrapContents = false,
            Margin = new Forms.Padding(0, 8, 0, 0)
        };
        commands.Controls.AddRange([_newTrueConf, _applyTrueConf, _removeTrueConf]);
        content.Controls.Add(commands, 0, 6);
        var footer = new Forms.FlowLayoutPanel { Dock = Forms.DockStyle.Top, AutoSize = true,
            FlowDirection = Forms.FlowDirection.TopDown, WrapContents = false, Margin = Forms.Padding.Empty };
        footer.Controls.Add(_trueConfError);
        footer.Controls.Add(new Forms.Label
        {
            Text = "Если клиент недоступен, открывается исходная ссылка.",
            AutoSize = true, Margin = new Forms.Padding(0, 6, 0, 0)
        });
        content.Controls.Add(footer, 0, 7);
        _trueConfServers.SelectedIndexChanged += (_, _) =>
        {
            if (_serverUpdating) return;
            int next = _trueConfServers.SelectedIndex;
            if (next == _serverIndex) return;
            if (ApplyTrueConfDraft())
                SelectTrueConfServer(next);
            else
                SetTrueConfSelection(_serverIndex);
        };
        _newTrueConf.Click += (_, _) => { if (ApplyTrueConfDraft()) { SelectTrueConfServer(-1); _trueConfOrganization.Select(); } };
        _applyTrueConf.Click += (_, _) => ApplyTrueConfDraft();
        _removeTrueConf.Click += (_, _) => RemoveTrueConfServer();
        _trueConfOrganization.TextChanged += (_, _) => ServerEditorChanged();
        _trueConfServer.TextChanged += (_, _) => ServerEditorChanged();
        _trueConfShortLinks.CheckedChanged += (_, _) => ServerEditorChanged();

        return ConferencePage("Запуск ВКС", content);
    }

    private Forms.TabPage ConferencePage(string title, Forms.TableLayoutPanel content)
    {
        var scroll = new Forms.Panel { Dock = Forms.DockStyle.Fill, AutoScroll = true, TabStop = false };
        content.Dock = Forms.DockStyle.Top;
        scroll.Controls.Add(content);
        // A Fill-docked child can suppress the WinForms scroll extent. Keep an
        // explicit vertical minimum in physical units after WinForms DPI scaling.
        void ResizeContent()
        {
            int minimum = content.MinimumSize.Height;
            var extent = new Size(0, minimum);
            if (scroll.AutoScrollMinSize != extent)
                scroll.AutoScrollMinSize = extent;
            int height = Math.Max(minimum, scroll.ClientSize.Height);
            if (content.Height != height)
                content.Height = height;
        }
        scroll.ClientSizeChanged += (_, _) => ResizeContent();
        content.SizeChanged += (_, _) => ResizeContent();
        ResizeContent();
        var page = new Forms.TabPage(title) { Font = _interfaceFont };
        page.Controls.Add(scroll);
        return page;
    }

    protected override bool ProcessDialogKey(Forms.Keys keyData)
    {
        if (keyData == Forms.Keys.Enter && _conferenceInput.Focused)
        {
            TryAddConferenceDomain();
            return true;
        }
        if (keyData == Forms.Keys.Enter && (_trueConfOrganization.Focused || _trueConfServer.Focused))
        {
            ApplyTrueConfDraft();
            return true;
        }
        return base.ProcessDialogKey(keyData);
    }

    private void LoadConferenceDomains(AgendaPreferences preferences)
    {
        _conferenceInput.Clear();
        _addConference.Enabled = false;
        SetConferenceError(null);
        _conferenceList.CancelEdit();
        var owners = preferences.ConfiguredConferenceOwners.ToDictionary(entry => entry.Domain, entry => entry.Owner,
            StringComparer.OrdinalIgnoreCase);
        _conferenceList.Rows.Clear();
        foreach (var domain in ConferenceDomains.NormalizeAll(preferences.ConferenceDomains))
            _conferenceList.Rows.Add(domain, owners.GetValueOrDefault(domain, ""));
        _conferenceList.CurrentCell = null;
        _conferenceList.ClearSelection();
        RefreshConferenceOwnerCells();
        UpdateConferenceList();
    }

    private string ConferenceDomainAt(int index) => (string)_conferenceList.Rows[index].Cells[0].Value!;
    private int SelectedConferenceIndex => _conferenceList.SelectedRows.Count == 0 ? -1 : _conferenceList.SelectedRows[0].Index;
    private string[] ReadConferenceDomains() => _conferenceList.Rows.Cast<Forms.DataGridViewRow>()
        .Select(row => (string)row.Cells[0].Value!).ToArray();
    private ConferenceOwner[] ReadConferenceOwners() => ConferenceDomains.NormalizeOwners(
        _conferenceList.Rows.Cast<Forms.DataGridViewRow>()
            .Select(row => new ConferenceOwner((string)row.Cells[0].Value!, row.Cells[1].Value as string ?? "")),
        ReadConferenceDomains());

    private TrueConfEndpoint? FindTrueConfOwner(string host) => ReadTrueConfServers().FirstOrDefault(server =>
        string.Equals(server.Host, host, StringComparison.OrdinalIgnoreCase));

    private void RefreshConferenceOwnerCells()
    {
        foreach (Forms.DataGridViewRow row in _conferenceList.Rows)
        {
            var server = FindTrueConfOwner((string)row.Cells[0].Value!);
            row.Cells[1].ReadOnly = server is not null;
            row.Cells[1].ToolTipText = server is null ? "" : "Организация задаётся во вкладке «Запуск ВКС».";
        }
        _conferenceList.Invalidate();
    }

    private void SelectConferenceRow(int index)
    {
        _conferenceList.ClearSelection();
        _conferenceList.CurrentCell = index >= 0 ? _conferenceList.Rows[index].Cells[1] : null;
        if (index >= 0) _conferenceList.Rows[index].Selected = true;
    }

    private void LoadConferenceLaunch(AgendaPreferences preferences)
    {
        Select(_preferTrueConf, preferences.PreferTrueConf);
        Select(_preferJitsi, preferences.PreferJitsi);
        _serverUpdating = true;
        try
        {
            _trueConfServers.Items.Clear();
            _trueConfServers.Items.AddRange(preferences.ConfiguredTrueConfServers);
        }
        finally { _serverUpdating = false; }
        SelectTrueConfServer(_trueConfServers.Items.Count > 0 ? 0 : -1);
        RefreshConferenceOwnerCells();
    }

    private TrueConfEndpoint[] ReadTrueConfServers() => _trueConfServers.Items.Cast<TrueConfEndpoint>().ToArray();

    private void SetTrueConfSelection(int index)
    {
        _serverUpdating = true;
        try { _trueConfServers.SelectedIndex = index; }
        finally { _serverUpdating = false; }
    }

    private void SelectTrueConfServer(int index)
    {
        _serverUpdating = true;
        try
        {
            _serverIndex = index;
            _trueConfServers.SelectedIndex = index;
            var server = index >= 0 ? (TrueConfEndpoint)_trueConfServers.Items[index] : null;
            _trueConfOrganization.Text = server?.Organization ?? "";
            _trueConfServer.Text = server?.Host ?? "";
            _trueConfShortLinks.Checked = server?.ShortLinks ?? false;
        }
        finally { _serverUpdating = false; }
        SetTrueConfError(null);
        UpdateServerButtons();
    }

    private void ServerEditorChanged()
    {
        if (_serverUpdating) return;
        SetTrueConfError(null);
        UpdateServerButtons();
    }

    private bool IsServerDraftEmpty => _serverIndex < 0 && string.IsNullOrWhiteSpace(_trueConfServer.Text) &&
        string.IsNullOrWhiteSpace(_trueConfOrganization.Text) && !_trueConfShortLinks.Checked;

    private void UpdateServerButtons()
    {
        _removeTrueConf.Enabled = _serverIndex >= 0;
        _applyTrueConf.Text = _serverIndex >= 0 ? "Изменить" : "Добавить";
        _applyTrueConf.Enabled = !IsServerDraftEmpty;
        _newTrueConf.Enabled = _serverIndex >= 0 || !IsServerDraftEmpty;
    }

    private bool ApplyTrueConfDraft()
    {
        if (IsServerDraftEmpty) return true;
        string host = ConferenceLaunch.NormalizeServer(_trueConfServer.Text);
        if (host.Length == 0)
        {
            SetTrueConfError("Введите домен сервера без https:// и пути.");
            return false;
        }
        var entries = ReadTrueConfServers();
        if (entries.Where((_, index) => index != _serverIndex).Any(server =>
            string.Equals(server.Host, host, StringComparison.OrdinalIgnoreCase)))
        {
            SetTrueConfError("Сервер с таким доменом уже добавлен.");
            return false;
        }
        var updated = new TrueConfEndpoint(host, _trueConfOrganization.Text.Trim(), _trueConfShortLinks.Checked);
        int index = _serverIndex;
        _serverUpdating = true;
        try
        {
            if (index >= 0) _trueConfServers.Items[index] = updated;
            else index = _trueConfServers.Items.Add(updated);
        }
        finally { _serverUpdating = false; }
        SelectTrueConfServer(index);
        RefreshConferenceOwnerCells();
        return true;
    }

    private void RemoveTrueConfServer()
    {
        if (_serverIndex < 0) return;
        int index = _serverIndex;
        _serverUpdating = true;
        try { _trueConfServers.Items.RemoveAt(index); }
        finally { _serverUpdating = false; }
        SelectTrueConfServer(Math.Min(index, _trueConfServers.Items.Count - 1));
        RefreshConferenceOwnerCells();
    }

    private void SetTrueConfError(string? error)
    {
        _trueConfError.Text = error ?? string.Empty;
        _trueConfError.Visible = error is not null;
        _trueConfServer.AccessibleDescription = error;
        if (error is not null)
        {
            _tabs.SelectedTab = _conferenceLaunchTab;
            if (_trueConfError.Parent is { } parent && parent.Parent?.Parent is Forms.Panel viewport)
                viewport.ScrollControlIntoView(_trueConfError);
            _trueConfServer.Select();
            _trueConfServer.SelectAll();
        }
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

        int existing = Array.FindIndex(ReadConferenceDomains(), item => string.Equals(item, domain, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
        {
            SelectConferenceRow(existing);
            SetConferenceError("Этот домен уже в списке.");
            return false;
        }

        int index = _conferenceList.Rows.Add(domain, "");
        _conferenceInput.Clear();
        RefreshConferenceOwnerCells();
        UpdateConferenceList();
        SelectConferenceRow(index);
        if (_tabs.SelectedTab == _conferenceLinksTab)
            _conferenceInput.Select();
        return true;
    }

    private void RemoveConferenceDomain()
    {
        int index = SelectedConferenceIndex;
        if (index < 0)
            return;

        _conferenceList.CancelEdit();
        _conferenceList.Rows.RemoveAt(index);
        SelectConferenceRow(Math.Min(index, _conferenceList.Rows.Count - 1));
        UpdateConferenceList();
        SetConferenceError(null);
        if (_conferenceList.Rows.Count == 0)
            _conferenceInput.Select();
    }

    private void UpdateConferenceList()
    {
        bool hasDomains = _conferenceList.Rows.Count != 0;
        _conferenceList.Visible = hasDomains;
        _conferenceEmpty.Visible = !hasDomains;
        _removeConference.Enabled = SelectedConferenceIndex >= 0;
    }

    private void SetConferenceError(string? error)
    {
        _conferenceError.Text = error ?? string.Empty;
        _conferenceError.Visible = error is not null;
        _conferenceInput.AccessibleDescription = error;
        if (error is null)
            return;

        _tabs.SelectedTab = _conferenceLinksTab;
        _conferenceInput.Select();
        _conferenceInput.SelectAll();
    }

}
