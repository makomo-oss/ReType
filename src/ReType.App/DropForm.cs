using ReType.Core;

namespace ReType.App;

/// <summary>
/// Small top-most drop target: drop or pick files, choose a target extension,
/// and convert in place or as a copy with live progress and cancel support.
/// </summary>
public sealed class DropForm : Form
{
    private static readonly Color IdleDropColor = SystemColors.Window;
    private static readonly Color HoverDropColor = Color.FromArgb(228, 242, 255);

    private readonly Func<string, string, bool, CancellationToken, Task<string?>> _convert;
    private readonly Action<bool>? _onKeepOriginalChanged;
    private readonly List<string> _files = [];
    private CancellationTokenSource? _activeCts;

    private readonly Label _instruction;
    private readonly ComboBox _targetCombo = new()
    {
        Location = new Point(80, 116),
        Size = new Size(112, 26),
        DropDownStyle = ComboBoxStyle.DropDownList,
    };
    private readonly Button _browseButton = new()
    {
        Text = "選択...",
        Location = new Point(200, 114),
        Size = new Size(84, 30),
    };
    private readonly Button _convertButton = new()
    {
        Text = "変換",
        Location = new Point(292, 114),
        Size = new Size(86, 30),
        Enabled = false,
    };
    private readonly Button _cancelButton = new()
    {
        Text = "キャンセル",
        Location = new Point(386, 114),
        Size = new Size(102, 30),
        Enabled = false,
    };
    private readonly CheckBox _keepOriginal = new()
    {
        Text = "元のファイルを残す（コピーして変換）",
        Location = new Point(12, 152),
        AutoSize = true,
    };
    private readonly ProgressBar _progressBar = new()
    {
        Location = new Point(12, 180),
        Size = new Size(476, 16),
        Style = ProgressBarStyle.Continuous,
    };
    private readonly Label _statusLabel = new()
    {
        Location = new Point(12, 206),
        Size = new Size(366, 22),
        ForeColor = SystemColors.GrayText,
    };
    private readonly Button _clearLogButton = new()
    {
        Text = "ログ消去",
        Location = new Point(388, 202),
        Size = new Size(100, 28),
    };
    private readonly TextBox _results = new()
    {
        Location = new Point(12, 236),
        Size = new Size(476, 136),
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
    };

    public DropForm(Func<string, string, Task<string?>> convert)
        : this((path, toExt, _, _) => convert(path, toExt))
    {
    }

    public DropForm(
        Func<string, string, bool, CancellationToken, Task<string?>> convert,
        bool keepOriginalDefault = false,
        Action<bool>? onKeepOriginalChanged = null)
    {
        _convert = convert;
        _onKeepOriginalChanged = onKeepOriginalChanged;

        Text = "ReType: ドロップ変換";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        TopMost = true;
        AllowDrop = true;
        ClientSize = new Size(500, 384);

        _instruction = new Label
        {
            Text = "ここにファイルをドロップ（またはクリックして選択）\n画像・動画・音声・文書に対応",
            Location = new Point(12, 12),
            Size = new Size(476, 92),
            TextAlign = ContentAlignment.MiddleCenter,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = IdleDropColor,
            Cursor = Cursors.Hand,
            AllowDrop = true,
        };
        _instruction.Click += OnBrowseClick;

        var targetLabel = new Label { Text = "変換先:", Location = new Point(12, 120), AutoSize = true };
        _browseButton.Click += OnBrowseClick;
        _convertButton.Click += OnConvertClick;
        _cancelButton.Click += (_, _) => _activeCts?.Cancel();
        _clearLogButton.Click += (_, _) => _results.Clear();

        _keepOriginal.Checked = keepOriginalDefault;
        _keepOriginal.CheckedChanged += (_, _) => _onKeepOriginalChanged?.Invoke(_keepOriginal.Checked);

        DragEnter += OnDragEnter;
        DragLeave += OnDragLeave;
        DragDrop += OnDragDrop;
        _instruction.DragEnter += OnDragEnter;
        _instruction.DragLeave += OnDragLeave;
        _instruction.DragDrop += OnDragDrop;
        FormClosing += (_, _) => _activeCts?.Cancel();

        Controls.AddRange([
            _instruction,
            targetLabel,
            _targetCombo,
            _browseButton,
            _convertButton,
            _cancelButton,
            _keepOriginal,
            _progressBar,
            _statusLabel,
            _clearLogButton,
            _results,
        ]);
    }

    private static bool HasFiles(DragEventArgs e) => e.Data?.GetDataPresent(DataFormats.FileDrop) == true;

    /// <summary>Inspection accessors for tests verifying SetFiles state.</summary>
    public IReadOnlyList<string> TargetFormatsForTest => _targetCombo.Items.Cast<string>().ToList();

    public bool ConvertEnabledForTest => _convertButton.Enabled;

    public string InstructionTextForTest => _instruction.Text;

    public bool KeepOriginalCheckedForTest => _keepOriginal.Checked;

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        if (HasFiles(e))
        {
            e.Effect = DragDropEffects.Copy;
            _instruction.BackColor = HoverDropColor;
        }
        else
        {
            e.Effect = DragDropEffects.None;
        }
    }

    private void OnDragLeave(object? sender, EventArgs e) => _instruction.BackColor = IdleDropColor;

    private void OnDragDrop(object? sender, DragEventArgs e)
    {
        _instruction.BackColor = IdleDropColor;
        if (!HasFiles(e))
        {
            return;
        }

        if (e.Data?.GetData(DataFormats.FileDrop) is string[] dropped)
        {
            SetFiles(dropped.Where(File.Exists).ToList());
        }
    }

    private void OnBrowseClick(object? sender, EventArgs e)
    {
        if (_activeCts is not null)
        {
            return;
        }

        using var dialog = new OpenFileDialog
        {
            Title = "変換するファイルを選択",
            Multiselect = true,
        };
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.FileNames.Length > 0)
        {
            SetFiles(dialog.FileNames);
        }
    }

    /// <summary>Registers the dropped files and offers the target formats they all accept.</summary>
    public void SetFiles(IReadOnlyList<string> files)
    {
        _files.Clear();
        _files.AddRange(files.Where(f => ConversionMatrix.CategoryOf(Path.GetExtension(f)) is not null));
        _targetCombo.Items.Clear();

        if (_files.Count == 0)
        {
            _instruction.Text = "対応していないファイルです";
            _convertButton.Enabled = false;
            _statusLabel.Text = string.Empty;
            return;
        }

        // Offer only formats every dropped file can convert to; mixed categories share nothing.
        var categories = _files
            .Select(f => ConversionMatrix.CategoryOf(Path.GetExtension(f)))
            .Distinct()
            .ToList();
        if (categories.Count > 1)
        {
            _instruction.Text = "複数のカテゴリが混在しています\n（同じカテゴリのファイルのみ一括変換できます）";
            _convertButton.Enabled = false;
            _statusLabel.Text = string.Empty;
            return;
        }

        foreach (var format in FormatsFor(categories[0]!.Value))
        {
            if (_files.All(f => ConversionMatrix.IsSupported(ConversionMatrix.Normalize(Path.GetExtension(f)), format)))
            {
                _targetCombo.Items.Add(format);
            }
        }

        var names = _files.Select(Path.GetFileName).Take(3).ToList();
        _instruction.Text = $"{_files.Count} 個のファイル\n{string.Join(", ", names)}{(_files.Count > 3 ? " ..." : string.Empty)}";

        if (_targetCombo.Items.Count > 0)
        {
            _targetCombo.SelectedIndex = 0;
            _convertButton.Enabled = true;
            _statusLabel.Text = $"{_files.Count} 件のファイルを変換できます";
        }
        else
        {
            _convertButton.Enabled = false;
            _statusLabel.Text = "共通の変換先形式がありません";
        }
    }

    private static IReadOnlyList<string> FormatsFor(ConversionCategory category) => category switch
    {
        ConversionCategory.Image => ConversionMatrix.ImageFormats,
        ConversionCategory.Video => ConversionMatrix.VideoFormats,
        ConversionCategory.Audio => ConversionMatrix.AudioFormats,
        ConversionCategory.Document => ConversionMatrix.DocumentFormats,
        _ => [],
    };

    private async void OnConvertClick(object? sender, EventArgs e)
    {
        if (_targetCombo.SelectedItem is not string toExt || _files.Count == 0)
        {
            return;
        }

        var filesToConvert = _files.ToList();
        var keepOriginal = _keepOriginal.Checked;
        _activeCts = new CancellationTokenSource();
        var ct = _activeCts.Token;

        _convertButton.Enabled = false;
        _browseButton.Enabled = false;
        _targetCombo.Enabled = false;
        _keepOriginal.Enabled = false;
        _cancelButton.Enabled = true;

        _progressBar.Minimum = 0;
        _progressBar.Maximum = filesToConvert.Count;
        _progressBar.Value = 0;

        var modeLabel = keepOriginal ? "コピー変換" : "上書き変換";
        _results.AppendText($"→ {toExt} に{modeLabel} ({filesToConvert.Count} 件)...{Environment.NewLine}");

        var succeeded = 0;
        var completed = 0;
        try
        {
            foreach (var file in filesToConvert)
            {
                if (ct.IsCancellationRequested)
                {
                    _results.AppendText($"キャンセルされました（残り {filesToConvert.Count - completed} 件をスキップ）{Environment.NewLine}");
                    break;
                }

                _statusLabel.Text = $"変換中 ({completed + 1} / {filesToConvert.Count}): {Path.GetFileName(file)}";
                var error = await _convert(file, toExt, keepOriginal, ct);
                completed++;
                _progressBar.Value = completed;
                if (error is null)
                {
                    succeeded++;
                }

                _results.AppendText($"{Path.GetFileName(file)}: {(error ?? "完了")}{Environment.NewLine}");
            }

            _statusLabel.Text = ct.IsCancellationRequested
                ? $"キャンセルしました（{succeeded} / {filesToConvert.Count} 件完了）"
                : $"完了: {succeeded} / {filesToConvert.Count} 件成功";
        }
        finally
        {
            _activeCts.Dispose();
            _activeCts = null;
            if (!IsDisposed)
            {
                _cancelButton.Enabled = false;
                _browseButton.Enabled = true;
                _targetCombo.Enabled = true;
                _keepOriginal.Enabled = true;
                _convertButton.Enabled = _targetCombo.Items.Count > 0;
            }
        }
    }
}
