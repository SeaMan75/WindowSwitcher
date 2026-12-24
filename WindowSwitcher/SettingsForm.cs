using System.Diagnostics;

namespace WindowSwitcher;

public sealed class SettingsForm : Form
{
    private readonly ConfigManager _config;
    private readonly string _configPath;
    private readonly Action? _onSaved;

    private readonly TextBox _txtSearch = new();
    private readonly DataGridView _grid = new();
    private readonly ComboBox _cmbProcesses = new();
    private readonly TextBox _txtChord = new();
    private readonly Button _btnRecord = new();
    private readonly Label _lblRecordHint = new();
    private readonly TextBox _txtProcess = new();
    private readonly TextBox _txtTitle = new();
    private readonly TextBox _txtPath = new();
    private readonly CheckBox _chkAdmin = new();
    private readonly CheckBox _chkAutoStart = new();
    private readonly NumericUpDown _numTimeout = new();

    private int _recordState;
    private string _recordedFirstStep = "";
    private bool _isDirty;
    private bool _isFillingEditor;




    private record RunningAppItem(string DisplayName, string ProcessName, string Title, string ExecutablePath)
    {
        public override string ToString() => DisplayName;
    }

    public SettingsForm(ConfigManager config, string configPath, Action? onSaved = null)
    {
        _config = config;
        _configPath = configPath;
        _onSaved = onSaved;

        Text = "Window Switcher — Настройка горячих клавиш";
        Size = new Size(860, 560);
        MinimumSize = new Size(760, 480);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9.5f);

        BuildLayout();
        LoadFromConfig();
        RefreshRunningProcesses();
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(12)
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _chkAutoStart.CheckedChanged += (_, _) => _isDirty = true;
        _numTimeout.ValueChanged += (_, _) => _isDirty = true;

        var topPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 8)
        };

        _chkAutoStart.Text = "Запускать вместе с Windows";
        _chkAutoStart.AutoSize = true;
        _chkAutoStart.Margin = new Padding(0, 4, 24, 0);

        var lblTimeout = new Label
        {
            Text = "Таймаут аккорда (мс):",
            AutoSize = true,
            Margin = new Padding(0, 5, 6, 0)
        };

        _numTimeout.Minimum = 100;
        _numTimeout.Maximum = 5000;
        _numTimeout.Increment = 50;
        _numTimeout.Width = 80;
        _numTimeout.Margin = new Padding(0, 2, 24, 0);

        _txtSearch.Width = 250;
        _txtSearch.PlaceholderText = "Поиск по аккорду, процессу или заголовку...";
        _txtSearch.TextChanged += (_, _) => FilterGridRows();

        topPanel.Controls.AddRange(new Control[] { _chkAutoStart, lblTimeout, _numTimeout, _txtSearch });
        root.Controls.Add(topPanel, 0, 0);

        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.ReadOnly = true;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.MultiSelect = false;
        _grid.RowHeadersVisible = false;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.BackgroundColor = SystemColors.Window;

        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Chord", HeaderText = "Аккорд", FillWeight = 18 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Process", HeaderText = "Процесс", FillWeight = 20 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Title", HeaderText = "Заголовок", FillWeight = 20 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Path", HeaderText = "Путь запуска", FillWeight = 32 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Admin",
            HeaderText = "Админ",
            FillWeight = 10,
            DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleCenter }
        });

        _grid.SelectionChanged += (_, _) => FillEditorFromSelectedRow();

        typeof(DataGridView).InvokeMember("DoubleBuffered",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.SetProperty,
            null, _grid, new object[] { true });

        _grid.BorderStyle = BorderStyle.None;
        _grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        _grid.GridColor = Color.FromArgb(235, 238, 242);
        _grid.EnableHeadersVisualStyles = false;
        _grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        _grid.ColumnHeadersHeight = 34;
        _grid.RowTemplate.Height = 30;
        _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(244, 246, 249);
        _grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(50, 55, 65);
        _grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = _grid.ColumnHeadersDefaultCellStyle.BackColor;
        _grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI Semibold", 9.5f);
        _grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(225, 238, 255);
        _grid.DefaultCellStyle.SelectionForeColor = Color.Black;
        _grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(250, 251, 253);

        root.Controls.Add(_grid, 0, 1);

        var editGroup = new GroupBox
        {
            Text = "Добавить или изменить привязку",
            Dock = DockStyle.Fill,
            AutoSize = true,
            Padding = new Padding(10),
            Margin = new Padding(0, 8, 0, 8)
        };

        var editGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 5,
            AutoSize = true
        };
        editGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        editGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        editGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        editGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        editGrid.Controls.Add(new Label { Text = "Открытое окно:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        var procPickerPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Margin = new Padding(0) };
        procPickerPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        procPickerPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _cmbProcesses.Dock = DockStyle.Fill;
        _cmbProcesses.DropDownStyle = ComboBoxStyle.DropDown;
        _cmbProcesses.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
        _cmbProcesses.AutoCompleteSource = AutoCompleteSource.ListItems;
        _cmbProcesses.SelectedIndexChanged += (_, _) => OnProcessPicked();

        var btnRefreshProc = new Button { Text = "Обновить", AutoSize = true };
        btnRefreshProc.Click += (_, _) => RefreshRunningProcesses();

        procPickerPanel.Controls.Add(_cmbProcesses, 0, 0);
        procPickerPanel.Controls.Add(btnRefreshProc, 1, 0);
        editGrid.SetColumnSpan(procPickerPanel, 3);
        editGrid.Controls.Add(procPickerPanel, 1, 0);

        editGrid.Controls.Add(new Label { Text = "Аккорд:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
        var chordPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Margin = new Padding(0) };
        chordPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        chordPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _txtChord.Dock = DockStyle.Fill;
        _txtChord.PlaceholderText = "Например: Ctrl+A, S";

        _btnRecord.Text = "Записать";
        _btnRecord.AutoSize = true;
        _btnRecord.Click += (_, _) => ToggleRecording();

        chordPanel.Controls.Add(_txtChord, 0, 0);
        chordPanel.Controls.Add(_btnRecord, 1, 0);
        editGrid.Controls.Add(chordPanel, 1, 1);

        _lblRecordHint.Text = "Формат: Ctrl+A, S (или нажмите «Записать»)";
        _lblRecordHint.ForeColor = SystemColors.GrayText;
        _lblRecordHint.AutoSize = true;
        _lblRecordHint.Anchor = AnchorStyles.Left;
        editGrid.SetColumnSpan(_lblRecordHint, 2);
        editGrid.Controls.Add(_lblRecordHint, 2, 1);

        editGrid.Controls.Add(new Label { Text = "Процесс:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 2);
        _txtProcess.Dock = DockStyle.Fill;
        _txtProcess.PlaceholderText = "Имя без .exe (sublime_text)";
        editGrid.Controls.Add(_txtProcess, 1, 2);

        editGrid.Controls.Add(new Label { Text = "Заголовок:", AutoSize = true, Anchor = AnchorStyles.Left }, 2, 2);
        _txtTitle.Dock = DockStyle.Fill;
        _txtTitle.PlaceholderText = "Часть заголовка (необязательно)";
        editGrid.Controls.Add(_txtTitle, 3, 2);

        editGrid.Controls.Add(new Label { Text = "Путь (.exe):", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 3);
        var pathPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Margin = new Padding(0) };
        pathPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pathPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _txtPath.Dock = DockStyle.Fill;
        _txtPath.PlaceholderText = "Для автозапуска, если окно закрыто";

        var btnBrowse = new Button { Text = "...", Width = 34 };
        btnBrowse.Click += (_, _) => BrowseExecutable();

        pathPanel.Controls.Add(_txtPath, 0, 0);
        pathPanel.Controls.Add(btnBrowse, 1, 0);
        editGrid.SetColumnSpan(pathPanel, 2);
        
        editGrid.Controls.Add(pathPanel, 1, 3);
        _chkAdmin.Text = "Запускать от администратора";
        _chkAdmin.AutoSize = true;
        _chkAdmin.Anchor = AnchorStyles.Left;
        editGrid.Controls.Add(_chkAdmin, 3, 3);
        var rowButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Margin = new Padding(0, 6, 0, 0)
        };
        var btnAdd = new Button { Text = "Добавить в список", AutoSize = true };
        btnAdd.Click += (_, _) =>
        {
            if (AddOrUpdateRow(forceAddNew: true))
                ClearEditor();
        };

        var btnDelete = new Button { Text = "Удалить выбранное", AutoSize = true };
        btnDelete.Click += (_, _) => DeleteSelectedRow();
        var btnClear = new Button { Text = "Очистить поля", AutoSize = true };
        btnClear.Click += (_, _) => ClearEditor();
        rowButtons.Controls.AddRange(new Control[] { btnAdd, btnDelete, btnClear });
        editGrid.SetColumnSpan(rowButtons, 4);
        editGrid.Controls.Add(rowButtons, 0, 4);
        editGroup.Controls.Add(editGrid);
        root.Controls.Add(editGroup, 0, 2);
        var bottomPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true
        };
        var btnCancel = new Button { Text = "Отмена", AutoSize = true };
        btnCancel.Click += (_, _) => Close();

        var btnSave = new Button { Text = "Сохранить в config.lua", AutoSize = true };
        btnSave.Click += (_, _) => SaveAndClose();
        bottomPanel.Controls.AddRange(new Control[] { btnCancel, btnSave });
        root.Controls.Add(bottomPanel, 0, 3);
        EventHandler markDirty = (_, _) => { if (!_isFillingEditor) _isDirty = true; };
        _txtChord.TextChanged += markDirty;
        _txtProcess.TextChanged += markDirty;
        _txtTitle.TextChanged += markDirty;
        _txtPath.TextChanged += markDirty;
        _chkAdmin.CheckedChanged += markDirty;
        CancelButton = btnCancel;
        Controls.Add(root);
    }
    private void LoadFromConfig()
    {
        _chkAutoStart.Checked = _config.AutoStart;
        _numTimeout.Value = Math.Clamp(_config.TimeoutMs, (int)_numTimeout.Minimum, (int)_numTimeout.Maximum);
        _grid.Rows.Clear();
        foreach (var (firstStep, secondMap) in _config.Chords)
        {
            string prefixStr = FormatStep(firstStep);
            foreach (var (secondKey, target) in secondMap)
            {
                string chordName = $"{prefixStr}, {FormatKey(secondKey)}";
                _grid.Rows.Add(chordName, target.ProcessName, target.TitlePart, target.ExecutablePath, target.RunAsAdmin ? "Да" : "");
            }
        }
        _isDirty = false;
    }
    private void RefreshRunningProcesses()
    {
        _cmbProcesses.Items.Clear();
        _cmbProcesses.Items.Add("— Выберите запущенную программу —");
        var items = Process.GetProcesses()
        .Where(p => p.MainWindowHandle != IntPtr.Zero && !string.IsNullOrWhiteSpace(p.MainWindowTitle))
        .OrderBy(p => p.ProcessName)
        .Select(p =>
        {
            string exePath = "";
            try { exePath = p.MainModule?.FileName ?? ""; } catch { }
            return new RunningAppItem($"{p.ProcessName} — {p.MainWindowTitle}", p.ProcessName, p.MainWindowTitle, exePath);
        })
        .ToList();
        foreach (var item in items)
            _cmbProcesses.Items.Add(item);
        _cmbProcesses.SelectedIndex = 0;
    }
    private void OnProcessPicked()
    {
        if (_cmbProcesses.SelectedItem is not RunningAppItem item)
            return;
        _txtProcess.Text = item.ProcessName;
        if (!string.IsNullOrEmpty(item.ExecutablePath))
            _txtPath.Text = item.ExecutablePath;
    }
    private void BrowseExecutable()
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "Программы (.exe)|.exe|Все файлы (.)|.",
            Title = "Выберите исполняемый файл"
        };
        if (dlg.ShowDialog() == DialogResult.OK)
        {
            _txtPath.Text = dlg.FileName;
            if (string.IsNullOrWhiteSpace(_txtProcess.Text))
                _txtProcess.Text = Path.GetFileNameWithoutExtension(dlg.FileName);
        }
    }
    private void ToggleRecording()
    {
        if (_recordState != 0)
        {
            StopRecording();
            return;
        }
        _recordState = 1;
        _recordedFirstStep = "";
        _btnRecord.Text = "Стоп";
        _lblRecordHint.ForeColor = Color.DarkRed;
        _lblRecordHint.Text = "Нажмите ПЕРВОЕ сочетание (например, Ctrl+A)...";
        Focus();
    }
    private void StopRecording()
    {
        _recordState = 0;
        _btnRecord.Text = "Записать";
        _lblRecordHint.ForeColor = SystemColors.GrayText;
        _lblRecordHint.Text = "Формат: Ctrl+A, S (или нажмите «Записать»)";
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_recordState == 0)
            return base.ProcessCmdKey(ref msg, keyData);
        Keys keyCode = (Keys)(int)msg.WParam;
        if (keyCode == Keys.ProcessKey)
            keyCode = keyData & Keys.KeyCode;
        if (keyCode is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or
        Keys.LControlKey or Keys.RControlKey or Keys.LShiftKey or Keys.RShiftKey or Keys.LMenu or Keys.RMenu)
        {
            return true;
        }
        if (_recordState == 1)
        {
            var mods = new List<string>();
            if (keyData.HasFlag(Keys.Control)) mods.Add("Ctrl");
            if (keyData.HasFlag(Keys.Alt)) mods.Add("Alt");
            if (keyData.HasFlag(Keys.Shift)) mods.Add("Shift");
            if (mods.Count == 0)
            {
                _lblRecordHint.Text = "Первый шаг должен включать Ctrl, Alt или Shift!";
                return true;
            }
            _recordedFirstStep = $"{string.Join("+", mods)}+{FormatKey(keyCode)}";
            _txtChord.Text = $"{_recordedFirstStep}, ...";
            _lblRecordHint.Text = "Теперь нажмите ВТОРУЮ клавишу аккорда...";
            _recordState = 2;
            return true;
        }
        if (_recordState == 2)
        {
            _txtChord.Text = $"{_recordedFirstStep}, {FormatKey(keyCode)}";
            StopRecording();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
    private void FillEditorFromSelectedRow()
    {
        if (_grid.SelectedRows.Count == 0) return;

        _isFillingEditor = true;
        try
        {
            var row = _grid.SelectedRows[0];
            _txtChord.Text = row.Cells["Chord"].Value?.ToString() ?? "";
            _txtProcess.Text = row.Cells["Process"].Value?.ToString() ?? "";
            _txtTitle.Text = row.Cells["Title"].Value?.ToString() ?? "";
            _txtPath.Text = row.Cells["Path"].Value?.ToString() ?? "";
            _chkAdmin.Checked = row.Cells["Admin"].Value?.ToString() == "Да";
        }
        finally
        {
            _isFillingEditor = false;
        }
    }

    private bool AddOrUpdateRow(bool silentIfEmpty = false, bool forceAddNew = false)
    {
        string chord = _txtChord.Text.Trim();
        string proc = _txtProcess.Text.Trim();
        string title = _txtTitle.Text.Trim();
        string path = _txtPath.Text.Trim();
        string adminText = _chkAdmin.Checked ? "Да" : "";

        if (silentIfEmpty && string.IsNullOrEmpty(chord) && string.IsNullOrEmpty(proc) && string.IsNullOrEmpty(title))
        {
            _isDirty = true;
            return true;
        }    

        if (!chord.Contains(','))
        {
            MessageBox.Show("Укажите корректный аккорд из двух шагов, например: Ctrl+A, S",
                "Ошибка ввода", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        if (string.IsNullOrEmpty(proc) && string.IsNullOrEmpty(title))
        {
            MessageBox.Show("Укажите хотя бы имя процесса или часть заголовка окна.",
                "Ошибка ввода", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        DataGridViewRow? existingRow = null;
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (string.Equals(row.Cells["Chord"].Value?.ToString()?.Trim(), chord, StringComparison.OrdinalIgnoreCase))
            {
                existingRow = row;
                break;
            }
        }

        // Если редактируем выбранную строку (нажали «Сохранить») и аккорд не конфликтует с другими строками
        if (!forceAddNew && _grid.SelectedRows.Count > 0 && (existingRow == null || existingRow == _grid.SelectedRows[0]))
        {
            var sel = _grid.SelectedRows[0];
            sel.Cells["Chord"].Value = chord;
            sel.Cells["Process"].Value = proc;
            sel.Cells["Title"].Value = title;
            sel.Cells["Path"].Value = path;
            sel.Cells["Admin"].Value = adminText;
            FilterGridRows();
            _isDirty = true;
            return true;
        }

        // Если такой аккорд уже есть в другой строке — спрашиваем о замене
        if (existingRow != null)
        {
            var answer = MessageBox.Show(
                $"Аккорд «{chord}» уже назначен на процесс «{existingRow.Cells["Process"].Value}».\n\nЗаменить существующую привязку?",
                "Дубликат горячей клавиши",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (answer != DialogResult.Yes)
                return false;

            existingRow.Cells["Chord"].Value = chord;
            existingRow.Cells["Process"].Value = proc;
            existingRow.Cells["Title"].Value = title;
            existingRow.Cells["Path"].Value = path;
            existingRow.Cells["Admin"].Value = adminText;
            FilterGridRows();
            _isDirty = true;
            return true;
        }

        int newIndex = _grid.Rows.Add(chord, proc, title, path, adminText);
        _grid.ClearSelection();
        _grid.Rows[newIndex].Selected = true;
        FilterGridRows();
        _isDirty = true;
        return true;
    }

    private void DeleteSelectedRow()
    {
        if (_grid.SelectedRows.Count > 0)
        {
            _grid.Rows.Remove(_grid.SelectedRows[0]);
            _isDirty = true;
        }
    }
    private void ClearEditor()
    {
        _isFillingEditor = true;
        try
        {
            StopRecording();
            _grid.ClearSelection();
            _txtChord.Clear();
            _txtProcess.Clear();
            _txtTitle.Clear();
            _txtPath.Clear();
            _chkAdmin.Checked = false;
            _cmbProcesses.SelectedIndex = 0;
        }
        finally
        {
            _isFillingEditor = false;
        }
    }

    private void FilterGridRows()
    {
        string query = _txtSearch.Text.Trim();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.IsNewRow) continue;
            if (string.IsNullOrEmpty(query))
            {
                row.Visible = true;
                continue;
            }
            string chord = row.Cells["Chord"].Value?.ToString() ?? "";
            string proc = row.Cells["Process"].Value?.ToString() ?? "";
            string title = row.Cells["Title"].Value?.ToString() ?? "";
            row.Visible = chord.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            proc.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            title.Contains(query, StringComparison.OrdinalIgnoreCase);
        }
    }
    private void SaveAndClose()
    {
        _grid.EndEdit();
        if (!string.IsNullOrWhiteSpace(_txtChord.Text))
        {
            if (!AddOrUpdateRow(silentIfEmpty: true))
                return;
        }
        var tempLines = new List<string>
        {
            $"autostart = {(_chkAutoStart.Checked ? "true" : "false")}",
            $"chord_timeout_ms = {(int)_numTimeout.Value}",
            "bindings = {"
        };

        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.IsNewRow) continue;
            string chord = EscapeLua(row.Cells["Chord"].Value?.ToString()?.Trim() ?? "");
            string proc = EscapeLua(row.Cells["Process"].Value?.ToString()?.Trim() ?? "");
            string title = EscapeLua(row.Cells["Title"].Value?.ToString()?.Trim() ?? "");
            string path = EscapeLua(row.Cells["Path"].Value?.ToString()?.Trim() ?? "");
            string adminStr = row.Cells["Admin"].Value?.ToString() == "Да" ? "true" : "false";
            if (string.IsNullOrEmpty(chord)) continue;
            char q = (char)34;
            tempLines.Add($"    [{q}{chord}{q}] = {{ process = {q}{proc}{q}, title = {q}{title}{q}, path = {q}{path}{q}, admin = {adminStr} }},");

        }
        tempLines.Add("}");
        try
        {
            File.WriteAllText(_configPath, string.Join(Environment.NewLine, tempLines));
            _isDirty = false;
            _onSaved?.Invoke();
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось сохранить файл {_configPath}:\n{ex.Message}",
            "Ошибка сохранения", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
    private static string FormatStep(ChordStep step)
    {
        var parts = new List<string>();
        if (step.Modifiers.HasFlag(KeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (step.Modifiers.HasFlag(KeyModifiers.Alt)) parts.Add("Alt");
        if (step.Modifiers.HasFlag(KeyModifiers.Shift)) parts.Add("Shift");
        parts.Add(FormatKey(step.Key));
        return string.Join("+", parts);
    }
    private static string FormatKey(Keys key)
    {
        if (key >= Keys.D0 && key <= Keys.D9)
            return ((int)(key - Keys.D0)).ToString();
        return key.ToString();
    }
    private static string EscapeLua(string value)
    {
        return value.Replace(((char)92).ToString(), new string((char)92, 2))
        .Replace(((char)34).ToString(), ((char)92).ToString() + (char)34);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_isDirty && e.CloseReason == CloseReason.UserClosing)
        {
            var result = MessageBox.Show(
                this,
                "Есть несохранённые изменения. Сохранить их в config.lua перед выходом?",
                "Несохранённые изменения",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Question);

            if (result == DialogResult.Yes)
            {
                e.Cancel = true;
                SaveAndClose();
                return;
            }

            if (result == DialogResult.Cancel)
            {
                e.Cancel = true;
                return;
            }
        }

        base.OnFormClosing(e);
    }

}