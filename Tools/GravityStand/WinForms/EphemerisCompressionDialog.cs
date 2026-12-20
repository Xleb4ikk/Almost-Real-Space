using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Galilego.Stand;
using Galilego.Universe;

namespace GravityStand.Win
{
    /// <summary>
    /// Separate BE2 → BG3 compression window. The stand always generates a full
    /// uncompressed product (BE2, float64 Chebyshev coefficients); this window takes an
    /// existing product (manifest.txt or any .bin of it), lets the user pick one of the
    /// calibrated compression strengths, shows the approximate final size for the
    /// current source and writes a new compressed product next to the stand's cache
    /// (manifest.txt + meta.json + BG3 .bin). No physics is re-run: the coefficients are
    /// only re-quantised and gzipped by BakedEphemeris.CompressPlainFile.
    /// </summary>
    internal sealed class EphemerisCompressionDialog : Form
    {
        private sealed class Preset
        {
            public string Name;
            public double BudgetMeters;
            public int K;
            public double Ratio; // measured BE2 bytes / BG3 bytes on the 99-body, 30-year product
            public string DirTag;

            // Delivered error against the uncompressed BE2 product, measured on 1970–2000
            // (99 bodies, 208 367 segments): 5 points inside every segment + both sides of
            // every interior seam. Position in metres, velocity in m/s; Seam* is the
            // left/right error jump across a segment boundary.
            public double MaxPosMeters;
            public double RmsPosMeters;
            public double MaxVelMps;
            public double SeamPosMeters;
            public double SeamVelMps;

            public double StepMeters
            {
                get { return Math.Pow(2d, -K); }
            }

            public string BudgetLabel
            {
                get { return BudgetMeters.ToString("0.###", CultureInfo.InvariantCulture) + " м"; }
            }

            public string StepLabel
            {
                get { return StepMeters.ToString("0.#####", CultureInfo.InvariantCulture) + " м"; }
            }
        }

        // Only the value-for-quality presets are kept; each next one has a 4× coarser
        // step, ~2 MB smaller 30-year file (62.01 MB BE2) and 4× larger error.
        // Ratios and errors measured on the 1970–2000 Gravity Stand product (99 bodies,
        // 208 367 segments, 62.01 MiB BE2) by re-encoding every BE2 segment to BG3 and
        // comparing against BE2 at every segment and seam.
        private static readonly Preset[] Presets =
        {
            new Preset
            {
                Name = "Эталон", BudgetMeters = 1d, K = 4, Ratio = 2.907d, DirTag = "bg3_1m",
                MaxPosMeters = 0.239d, RmsPosMeters = 0.080d, MaxVelMps = 1.205e-4d,
                SeamPosMeters = 0.319d, SeamVelMps = 8.44e-4d
            },
            new Preset
            {
                Name = "Оптимум", BudgetMeters = 4d, K = 2, Ratio = 3.213d, DirTag = "bg3_4m",
                MaxPosMeters = 1.000d, RmsPosMeters = 0.315d, MaxVelMps = 4.78e-4d,
                SeamPosMeters = 1.346d, SeamVelMps = 3.77e-3d
            },
            new Preset
            {
                Name = "Сильное", BudgetMeters = 16d, K = 0, Ratio = 3.594d, DirTag = "bg3_16m",
                MaxPosMeters = 3.724d, RmsPosMeters = 1.233d, MaxVelMps = 1.82e-3d,
                SeamPosMeters = 5.000d, SeamVelMps = 1.60e-2d
            },
            new Preset
            {
                Name = "Грубое", BudgetMeters = 64d, K = -2, Ratio = 4.052d, DirTag = "bg3_64m",
                MaxPosMeters = 15.517d, RmsPosMeters = 4.750d, MaxVelMps = 8.21e-3d,
                SeamPosMeters = 20.396d, SeamVelMps = 5.80e-2d
            },
        };

        private const int DefaultPresetIndex = 1; // Оптимум · 4 м — лучший баланс размера и ошибки

        private sealed class SourceCheck
        {
            public string Directory;
            public string ManifestPath;
            public GravityStandBakeInfo Info;
            public int BodyCount;
            public int SegmentCount;
            public long BinBytes;
        }

        private sealed class PressResult
        {
            public string Directory;
            public long SourceBytes;
            public long ResultBytes;
            public int Files;
            public double Seconds;
        }

        private TextBox sourceBox;
        private Button sourceBrowseButton;
        private Label sourceSummary;
        private ListView presetList;
        private TextBox destinationBox;
        private Button destinationBrowseButton;
        private ProgressBar progressBar;
        private Label statusLabel;
        private Button compressButton;
        private Button loadButton;
        private Button openFolderButton;
        private Button closeButton;

        private SourceCheck source;
        private Preset selectedPreset;
        private bool updatingDestination;
        private bool destinationEdited;
        private bool busy;
        private PressResult lastResult;
        private System.Windows.Forms.Timer progressTimer;
        private int workerDoneCount;
        private int workerTotalFiles;

        /// <summary>Set when the user presses «Загрузить в стенд»: product directory to load.</summary>
        public string LoadDirectory { get; private set; }

        public EphemerisCompressionDialog(string initialSource)
        {
            Text = "Сжатие эфемерид (BE2 → BG3)";
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Font;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(900, 450);
            BuildUi();
            PopulatePresets();

            FormClosing += (s, e) =>
            {
                if (busy) e.Cancel = true;
                if (progressTimer != null) progressTimer.Stop();
            };

            // UI-thread progress pump: the worker only bumps an atomic counter, so a late
            // progress tick can never overwrite the final «Готово» status.
            progressTimer = new System.Windows.Forms.Timer { Interval = 50 };
            progressTimer.Tick += (s, e) =>
            {
                if (!busy) return;
                int done = System.Threading.Volatile.Read(ref workerDoneCount);
                progressBar.Value = Math.Max(0, Math.Min(1000, (int)(1000d * done / Math.Max(1, workerTotalFiles))));
                statusLabel.Text = "сжатие " + done + "/" + workerTotalFiles + "…";
            };

            if (!string.IsNullOrEmpty(initialSource))
            {
                sourceBox.Text = initialSource;
                TryLoadSource(initialSource);
            }
            else
            {
                ShowSourceHint();
            }

            UpdateButtons();
        }

        // ------------------------------------------------------------ UI

        private void BuildUi()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 8,
                Padding = new Padding(10, 8, 10, 8)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(root);

            var sourceRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 2) };
            sourceRow.Controls.Add(new Label { Text = "Файл продукта:", AutoSize = true, Margin = new Padding(0, 7, 6, 0) });
            sourceBox = new TextBox { Width = 610, Margin = new Padding(0, 4, 6, 0) };
            sourceBox.Leave += (s, e) => { if (!busy && !string.IsNullOrWhiteSpace(sourceBox.Text)) TryLoadSource(sourceBox.Text); };
            sourceRow.Controls.Add(sourceBox);
            sourceBrowseButton = new Button { Text = "Обзор…", AutoSize = true, Margin = new Padding(0, 2, 0, 0) };
            sourceBrowseButton.Click += (s, e) => OnBrowseSource();
            sourceRow.Controls.Add(sourceBrowseButton);
            root.Controls.Add(sourceRow, 0, 0);

            sourceSummary = new Label
            {
                AutoSize = true,
                Margin = new Padding(0, 2, 0, 8),
                ForeColor = SystemColors.GrayText
            };
            root.Controls.Add(sourceSummary, 0, 1);

            root.Controls.Add(new Label
            {
                Text = "Пресеты сжатия (выберите строку; «≈ Итог» — оценка размера для выбранного источника):",
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 3)
            }, 0, 2);

            presetList = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                HideSelection = false,
                MultiSelect = false,
                GridLines = true,
                ShowItemToolTips = true,
                HeaderStyle = ColumnHeaderStyle.Nonclickable,
                Margin = new Padding(0, 0, 0, 6)
            };
            presetList.Columns.Add("Пресет", 160);
            presetList.Columns.Add("Ошибка позиции max / RMS", 180);
            presetList.Columns.Add("Ошибка скорости max", 140);
            presetList.Columns.Add("Шов: позиция / скорость", 180);
            presetList.Columns.Add("≈ Итог", 95);
            presetList.Columns.Add("Сжатие", 65);
            presetList.SelectedIndexChanged += (s, e) => OnPresetChanged();
            root.Controls.Add(presetList, 0, 3);

            var destRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 4) };
            destRow.Controls.Add(new Label { Text = "Куда сохранить:", AutoSize = true, Margin = new Padding(0, 7, 6, 0) });
            destinationBox = new TextBox { Width = 598, Margin = new Padding(0, 4, 6, 0) };
            destinationBox.TextChanged += (s, e) =>
            {
                if (updatingDestination) return;
                destinationEdited = true;
                ResetResult();
            };
            destRow.Controls.Add(destinationBox);
            destinationBrowseButton = new Button { Text = "Обзор…", AutoSize = true, Margin = new Padding(0, 2, 0, 0) };
            destinationBrowseButton.Click += (s, e) => OnBrowseDestination();
            destRow.Controls.Add(destinationBrowseButton);
            root.Controls.Add(destRow, 0, 4);

            var progressRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 4) };
            progressBar = new ProgressBar { Width = 220, Height = 16, Minimum = 0, Maximum = 1000, Margin = new Padding(0, 7, 8, 0) };
            progressRow.Controls.Add(progressBar);
            statusLabel = new Label { Text = "выберите продукт и силу сжатия", AutoSize = true, Margin = new Padding(0, 6, 0, 0), ForeColor = SystemColors.GrayText };
            progressRow.Controls.Add(statusLabel);
            root.Controls.Add(progressRow, 0, 5);

            var presetNote = new Label
            {
                AutoSize = true,
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(0, 2, 0, 6),
                Text = "Ошибки замерены на продукте 1970–2000 (99 тел, 208 367 сегментов) против несжатого BE2: 5 точек на сегмент + все швы.\n"
                    + "Позиция — max / RMS; скорость — max; «Шов» — скачок ошибки между сегментами. Гарантия формата: позиция ≤ бюджета/2."
            };
            root.Controls.Add(presetNote, 0, 6);

            var buttonsRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = false,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Padding(0, 2, 0, 0)
            };
            closeButton = new Button { Text = "Закрыть", AutoSize = true, MinimumSize = new Size(84, 26), Margin = new Padding(6, 0, 0, 0) };
            closeButton.Click += (s, e) => { if (!busy) Close(); };
            buttonsRow.Controls.Add(closeButton);
            loadButton = new Button { Text = "Загрузить в стенд", AutoSize = true, MinimumSize = new Size(130, 26), Margin = new Padding(6, 0, 0, 0) };
            loadButton.Click += (s, e) => OnLoadIntoStand();
            buttonsRow.Controls.Add(loadButton);
            openFolderButton = new Button { Text = "Открыть папку", AutoSize = true, MinimumSize = new Size(110, 26), Margin = new Padding(6, 0, 0, 0) };
            openFolderButton.Click += (s, e) => OnOpenFolder();
            buttonsRow.Controls.Add(openFolderButton);
            compressButton = new Button { Text = "Сжать", AutoSize = true, MinimumSize = new Size(90, 26), Margin = new Padding(6, 0, 0, 0) };
            compressButton.Click += (s, e) => OnCompressClicked();
            buttonsRow.Controls.Add(compressButton);
            root.Controls.Add(buttonsRow, 0, 7);

            CancelButton = closeButton;
        }

        private void PopulatePresets()
        {
            presetList.BeginUpdate();
            try
            {
                presetList.Items.Clear();
                foreach (Preset p in Presets)
                {
                    var item = new ListViewItem(p.Name + " · " + p.BudgetLabel);
                    item.SubItems.Add(FormatMeters(p.MaxPosMeters) + " / " + FormatMeters(p.RmsPosMeters));
                    item.SubItems.Add(FormatMmPerSec(p.MaxVelMps));
                    item.SubItems.Add(FormatMeters(p.SeamPosMeters) + " / " + FormatMmPerSec(p.SeamVelMps));
                    item.SubItems.Add("—");
                    item.SubItems.Add("×" + p.Ratio.ToString("F2", CultureInfo.InvariantCulture));
                    item.ToolTipText = "Бюджет " + p.BudgetLabel + ", шаг квантования " + p.StepLabel
                        + ", K=" + p.K.ToString(CultureInfo.InvariantCulture)
                        + "; гарантия позиции ≤ " + FormatMeters(p.BudgetMeters * 0.5d)
                        + ". Ошибки измерены против несжатого BE2 (99 тел, 1970–2000).";
                    item.Tag = p;
                    presetList.Items.Add(item);
                }

                presetList.Items[DefaultPresetIndex].Selected = true;
                presetList.Items[DefaultPresetIndex].Focused = true;
            }
            finally
            {
                presetList.EndUpdate();
            }

            selectedPreset = Presets[DefaultPresetIndex];
        }

        private void ShowSourceHint()
        {
            sourceSummary.ForeColor = SystemColors.GrayText;
            sourceSummary.Text = "Выберите manifest.txt или любой .bin готового продукта (генерация стенда всегда пишет несжатый BE2).";
        }

        // ------------------------------------------------------------ source

        private string InitialBrowseDirectory()
        {
            try
            {
                if (source != null && Directory.Exists(source.Directory)) return source.Directory;
                string text = (sourceBox.Text ?? string.Empty).Trim().Trim('"');
                if (!string.IsNullOrEmpty(text))
                {
                    if (Directory.Exists(text)) return text;
                    string dir = Path.GetDirectoryName(text);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) return dir;
                }

                if (Directory.Exists(DataPaths.PrebakedDirectory)) return DataPaths.PrebakedDirectory;
            }
            catch
            {
            }

            return null;
        }

        private void OnBrowseSource()
        {
            if (busy) return;
            using (var dlg = new OpenFileDialog
            {
                Title = "Выберите файл эфемериды (manifest.txt или .bin)",
                Filter = "Эфемериды Gravity Stand (manifest.txt, *.bin)|manifest.txt;meta.json;*.bin|Все файлы (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false
            })
            {
                string initial = InitialBrowseDirectory();
                if (!string.IsNullOrEmpty(initial)) dlg.InitialDirectory = initial;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                sourceBox.Text = dlg.FileName;
                TryLoadSource(dlg.FileName);
            }
        }

        private static string ResolveSourceDirectory(string rawPath)
        {
            try
            {
                string path = (rawPath ?? string.Empty).Trim().Trim('"');
                if (Directory.Exists(path)) return Path.GetFullPath(path);
                if (File.Exists(path)) return Path.GetFullPath(Path.GetDirectoryName(path) ?? string.Empty);
            }
            catch
            {
            }

            return null;
        }

        private void TryLoadSource(string rawPath)
        {
            // Leaving the source box or re-validating the same product must not reset a
            // customised destination / finished result.
            string sameDir = ResolveSourceDirectory(rawPath);
            if (source != null && !busy && sameDir != null && string.Equals(sameDir, source.Directory, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string error = null;
            var check = new SourceCheck();
            try
            {
                string path = (rawPath ?? string.Empty).Trim().Trim('"');
                if (path.Length == 0)
                {
                    error = "Укажите manifest.txt или .bin продукта.";
                }
                else if (Directory.Exists(path))
                {
                    check.Directory = Path.GetFullPath(path);
                }
                else if (File.Exists(path))
                {
                    check.Directory = Path.GetFullPath(Path.GetDirectoryName(path) ?? string.Empty);
                }
                else
                {
                    error = "Путь не найден: " + path;
                }

                if (error == null)
                {
                    check.ManifestPath = Path.Combine(check.Directory, "manifest.txt");
                    string metaPath = Path.Combine(check.Directory, "meta.json");
                    if (!File.Exists(check.ManifestPath))
                    {
                        error = "В каталоге нет manifest.txt: " + check.Directory;
                    }
                    else if (!File.Exists(metaPath))
                    {
                        error = "В каталоге нет meta.json (это не продукт Gravity Stand): " + check.Directory;
                    }

                    if (error == null)
                    {
                        check.Info = GravityStandEphemerisService.TryReadMeta(check.Directory);
                        if (check.Info == null)
                        {
                            error = "meta.json не читается: " + metaPath;
                        }
                    }
                }

                if (error == null)
                {
                    string[] lines = File.ReadAllLines(check.ManifestPath);
                    int files = 0;
                    int segments = 0;
                    long binBytes = 0L;
                    foreach (string line in lines)
                    {
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        int tab = line.IndexOf('\t');
                        if (tab <= 0 || tab + 1 >= line.Length)
                        {
                            error = "manifest.txt: строка без имени файла: «" + line + "»";
                            break;
                        }

                        string fileName = line.Substring(tab + 1).Trim();
                        string binPath = Path.Combine(check.Directory, fileName);
                        if (!File.Exists(binPath))
                        {
                            error = "В каталоге нет файла из manifest.txt: " + fileName;
                            break;
                        }

                        long length = new FileInfo(binPath).Length;
                        if (length < 75L)
                        {
                            error = "Файл слишком короткий: " + fileName;
                            break;
                        }

                        byte[] head = new byte[11];
                        using (var fs = new FileStream(binPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                        {
                            if (fs.Length < 75L || fs.Read(head, 0, head.Length) != head.Length)
                            {
                                error = "Не удалось прочитать заголовок: " + fileName;
                                break;
                            }
                        }

                        if (head[0] != (byte)'B' || head[1] != (byte)'E' || head[2] != (byte)'2')
                        {
                            string magic = ((char)head[0]).ToString() + (char)head[1] + (char)head[2];
                            error = "Файл " + fileName + " не в формате BE2 (" + magic + ")"
                                + (head[0] == (byte)'B' && head[1] == (byte)'G' ? " — продукт уже сжат, нужен несжатый BE2." : ".");
                            break;
                        }

                        int degree = BitConverter.ToInt32(head, 3);
                        int segCount = BitConverter.ToInt32(head, 7);
                        if (degree < 1 || degree > 32 || segCount <= 0)
                        {
                            error = "Некорректный заголовок BE2: " + fileName;
                            break;
                        }

                        int stride = 3 * (degree + 1);
                        long expected = 27L + ((long)segCount * stride * 8L) + 48L;
                        if (length != expected)
                        {
                            error = "Размер " + fileName + " не совпадает с заголовком BE2 (" + length + " вместо " + expected + " байт).";
                            break;
                        }

                        files++;
                        segments += segCount;
                        binBytes += length;
                    }

                    if (error == null && files == 0)
                    {
                        error = "manifest.txt пуст.";
                    }

                    if (error == null)
                    {
                        check.BodyCount = files;
                        check.SegmentCount = segments;
                        check.BinBytes = binBytes;
                    }
                }
            }
            catch (Exception ex)
            {
                error = "Ошибка чтения источника: " + ex.Message;
            }

            if (error != null)
            {
                SetSourceError(error);
                return;
            }

            source = check;
            destinationEdited = false;
            sourceSummary.ForeColor = SystemColors.ControlText;
            sourceSummary.Text = string.Format(
                CultureInfo.InvariantCulture,
                "{0} тел · {1} сегментов · {2} · BE2, без сжатия · {3}",
                source.BodyCount,
                source.SegmentCount.ToString("N0", CultureInfo.InvariantCulture),
                FormatSize(source.BinBytes),
                source.Directory);
            UpdatePresetEstimates();
            UpdateDefaultDestination();
            statusLabel.ForeColor = SystemColors.GrayText;
            statusLabel.Text = "готов к сжатию";
            lastResult = null;
            progressBar.Value = 0;
            UpdateButtons();
        }

        private void SetSourceError(string message)
        {
            source = null;
            lastResult = null;
            sourceSummary.ForeColor = Color.Firebrick;
            sourceSummary.Text = message;
            UpdatePresetEstimates();
            UpdateButtons();
        }

        private void UpdatePresetEstimates()
        {
            bool have = source != null;
            presetList.BeginUpdate();
            try
            {
                for (int i = 0; i < Presets.Length; i++)
                {
                    ListViewItem item = presetList.Items[i];
                    if (have)
                    {
                        double mb = source.BinBytes / Presets[i].Ratio / 1048576d;
                        item.SubItems[4].Text = "≈ " + mb.ToString("F2", CultureInfo.InvariantCulture) + " МБ";
                    }
                    else
                    {
                        item.SubItems[4].Text = "—";
                    }
                }
            }
            finally
            {
                presetList.EndUpdate();
            }
        }

        private void OnPresetChanged()
        {
            if (presetList.SelectedItems.Count == 0) return;
            selectedPreset = (Preset)presetList.SelectedItems[0].Tag;
            ResetResult();
            UpdateDefaultDestination();
            UpdateButtons();
        }

        private void ResetResult()
        {
            if (busy || lastResult == null) return;
            lastResult = null;
            statusLabel.ForeColor = SystemColors.GrayText;
            statusLabel.Text = source != null ? "готов к сжатию" : "выберите продукт и силу сжатия";
            progressBar.Value = 0;
            UpdateButtons();
        }

        // ------------------------------------------------------------ destination

        private void UpdateDefaultDestination()
        {
            if (source == null || selectedPreset == null) return;
            if (destinationEdited) return;
            string dirName = Path.GetFileName(source.Directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrEmpty(dirName)) dirName = "ephemeris";
            string dest = Path.Combine(DataPaths.CacheRoot, dirName + "_" + selectedPreset.DirTag);
            updatingDestination = true;
            try
            {
                destinationBox.Text = dest;
            }
            finally
            {
                updatingDestination = false;
            }
        }

        private void OnBrowseDestination()
        {
            if (busy) return;
            using (var dlg = new FolderBrowserDialog
            {
                Description = "Каталог для сжатого продукта (manifest.txt + meta.json + BG3 .bin)",
                ShowNewFolderButton = true
            })
            {
                try
                {
                    string current = (destinationBox.Text ?? string.Empty).Trim().Trim('"');
                    if (current.Length > 0 && Directory.Exists(current)) dlg.SelectedPath = current;
                    else if (current.Length > 0 && Directory.Exists(Path.GetDirectoryName(current))) dlg.SelectedPath = Path.GetDirectoryName(current);
                    else
                    {
                        Directory.CreateDirectory(DataPaths.CacheRoot);
                        dlg.SelectedPath = DataPaths.CacheRoot;
                    }
                }
                catch
                {
                }

                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                updatingDestination = true;
                try
                {
                    destinationBox.Text = dlg.SelectedPath;
                }
                finally
                {
                    updatingDestination = false;
                }

                destinationEdited = true;
                UpdateButtons();
            }
        }

        // ------------------------------------------------------------ compression

        private async void OnCompressClicked()
        {
            if (busy) return;
            if (source == null)
            {
                TryLoadSource(sourceBox.Text);
                if (source == null) return;
            }

            if (selectedPreset == null) return;
            string destRaw = (destinationBox.Text ?? string.Empty).Trim().Trim('"');
            if (destRaw.Length == 0)
            {
                MessageBox.Show(this, "Укажите каталог для сжатого продукта.", "Сжатие эфемерид", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string destFull;
            string sourceFull;
            try
            {
                destFull = Path.GetFullPath(destRaw).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                sourceFull = Path.GetFullPath(source.Directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Некорректный путь: " + ex.Message, "Сжатие эфемерид", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (IsSameOrInside(destFull, sourceFull))
            {
                MessageBox.Show(this,
                    "Каталог результата не должен совпадать с источником или лежать внутри него:\n" + destFull,
                    "Сжатие эфемерид", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (Directory.Exists(destFull) && HasAnyEntries(destFull))
            {
                DialogResult answer = MessageBox.Show(this,
                    "Каталог уже существует:\n" + destFull + "\n\nПерезаписать manifest.txt, meta.json и *.bin в нём?",
                    "Сжатие эфемерид", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (answer != DialogResult.Yes) return;
            }

            Preset preset = selectedPreset;
            SourceCheck check = source;
            SetBusy(true);
            progressBar.Value = 0;
            statusLabel.ForeColor = SystemColors.ControlText;
            statusLabel.Text = "сжатие 0/" + check.BodyCount + "…";
            workerTotalFiles = check.BodyCount;
            System.Threading.Interlocked.Exchange(ref workerDoneCount, 0);
            progressTimer.Start();

            try
            {
                PressResult result = await Task.Run(() => CompressProduct(check, destFull, preset, done => System.Threading.Interlocked.Exchange(ref workerDoneCount, done)));
                progressTimer.Stop();
                lastResult = result;
                progressBar.Value = 1000;
                double ratio = result.ResultBytes > 0L ? (double)result.SourceBytes / result.ResultBytes : 1d;
                statusLabel.ForeColor = Color.ForestGreen;
                statusLabel.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    "Готово: {0} вместо {1} (×{2:F2}) · {3} · позиция max {4} / RMS {5} · {6} файлов, {7:F1} с",
                    FormatSize(result.ResultBytes),
                    FormatSize(result.SourceBytes),
                    ratio,
                    preset.Name,
                    FormatMeters(preset.MaxPosMeters),
                    FormatMeters(preset.RmsPosMeters),
                    result.Files,
                    result.Seconds);
            }
            catch (Exception ex)
            {
                progressTimer.Stop();
                statusLabel.ForeColor = Color.Firebrick;
                statusLabel.Text = "ошибка сжатия";
                MessageBox.Show(this, ex.Message, "Ошибка сжатия эфемерид", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                progressTimer.Stop();
                SetBusy(false);
            }
        }

        private static PressResult CompressProduct(SourceCheck check, string destinationDir, Preset preset, Action<int> report)
        {
            var watch = Stopwatch.StartNew();
            var files = new List<string>();
            foreach (string line in File.ReadAllLines(check.ManifestPath))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                int tab = line.IndexOf('\t');
                if (tab <= 0 || tab + 1 >= line.Length)
                {
                    throw new InvalidDataException("manifest.txt: строка без имени файла: «" + line + "»");
                }

                files.Add(line.Substring(tab + 1).Trim());
            }

            if (files.Count == 0)
            {
                throw new InvalidDataException("manifest.txt пуст.");
            }

            try
            {
                Directory.CreateDirectory(destinationDir);
                DeleteProductFiles(destinationDir);

                long total = 0L;
                int done = 0;
                foreach (string file in files)
                {
                    string src = Path.Combine(check.Directory, file);
                    string dst = Path.Combine(destinationDir, file);
                    total += BakedEphemeris.CompressPlainFile(src, dst, preset.BudgetMeters);
                    done++;
                    report?.Invoke(done);
                }

                File.Copy(check.ManifestPath, Path.Combine(destinationDir, "manifest.txt"), true);
                GravityStandBakeInfo info = GravityStandEphemerisService.TryReadMeta(check.Directory);
                if (info == null)
                {
                    throw new InvalidDataException("meta.json источника не читается: " + check.Directory);
                }

                info.directory = destinationDir;
                info.compress = true;
                info.quantBudgetMeters = preset.BudgetMeters;
                info.bytes = total;
                string note = " → сжато BG3: пресет «" + preset.Name + "», бюджет " + preset.BudgetLabel
                    + ", шаг " + preset.StepLabel + ", K=" + preset.K.ToString(CultureInfo.InvariantCulture)
                    + " (измерено: позиция max " + FormatMeters(preset.MaxPosMeters)
                    + " / RMS " + FormatMeters(preset.RmsPosMeters)
                    + ", скорость max " + FormatMmPerSec(preset.MaxVelMps) + ")";
                if (info.settingsDescription == null) info.settingsDescription = string.Empty;
                if (!info.settingsDescription.Contains("сжато BG3"))
                {
                    info.settingsDescription += note;
                }

                GravityStandEphemerisService.WriteMeta(destinationDir, info);
                watch.Stop();
                return new PressResult
                {
                    Directory = destinationDir,
                    SourceBytes = check.BinBytes,
                    ResultBytes = total,
                    Files = files.Count,
                    Seconds = watch.Elapsed.TotalSeconds
                };
            }
            catch
            {
                // Do not leave a half-written product (meta.json is written last, but clean
                // the loose .bin files too so the folder does not look like a valid product).
                try
                {
                    DeleteProductFiles(destinationDir);
                }
                catch
                {
                }

                throw;
            }
        }

        private static void DeleteProductFiles(string directory)
        {
            if (!Directory.Exists(directory)) return;
            foreach (string file in Directory.GetFiles(directory))
            {
                string name = Path.GetFileName(file);
                if (name.Equals("manifest.txt", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("meta.json", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(file);
                }
            }
        }

        private static bool HasAnyEntries(string directory)
        {
            try
            {
                return Directory.GetFiles(directory).Length > 0 || Directory.GetDirectories(directory).Length > 0;
            }
            catch
            {
                return true;
            }
        }

        private static bool IsSameOrInside(string path, string root)
        {
            if (string.Equals(path, root, StringComparison.OrdinalIgnoreCase)) return true;
            string prefix = root.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ? root : root + Path.DirectorySeparatorChar;
            return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------ buttons

        private void OnLoadIntoStand()
        {
            if (busy || lastResult == null) return;
            if (!File.Exists(Path.Combine(lastResult.Directory, "manifest.txt")))
            {
                MessageBox.Show(this,
                    "Сжатый продукт не найден (каталог удалён?):\n" + lastResult.Directory,
                    "Загрузка в стенд", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            LoadDirectory = lastResult.Directory;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void OnOpenFolder()
        {
            string dir = lastResult != null ? lastResult.Directory : (destinationBox.Text ?? string.Empty).Trim().Trim('"');
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                MessageBox.Show(this, "Каталог ещё не создан.", "Открыть папку", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Не удалось открыть папку: " + ex.Message, "Открыть папку", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void SetBusy(bool value)
        {
            busy = value;
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            bool idle = !busy;
            sourceBox.Enabled = idle;
            sourceBrowseButton.Enabled = idle;
            presetList.Enabled = idle;
            destinationBox.Enabled = idle;
            destinationBrowseButton.Enabled = idle;
            closeButton.Enabled = idle;
            compressButton.Enabled = idle && source != null && selectedPreset != null;
            loadButton.Enabled = idle && lastResult != null;
            openFolderButton.Enabled = idle && Directory.Exists(
                lastResult != null ? lastResult.Directory : (destinationBox.Text ?? string.Empty).Trim().Trim('"'));
        }

        private static string FormatSize(long bytes)
        {
            return (bytes / 1048576d).ToString("F2", CultureInfo.InvariantCulture) + " МБ";
        }

        private static string FormatMeters(double metres)
        {
            return metres.ToString("0.000", CultureInfo.InvariantCulture) + " м";
        }

        private static string FormatMmPerSec(double metresPerSecond)
        {
            return (metresPerSecond * 1000d).ToString("0.00", CultureInfo.InvariantCulture) + " мм/с";
        }
    }
}
