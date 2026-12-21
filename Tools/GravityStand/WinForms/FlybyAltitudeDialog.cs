using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace GravityStand.Win
{
    /// <summary>
    /// Test-stand-only editor for per-planet minimum flyby altitudes (km).
    /// The stand's planner world turns these values into the per-stop rpMin floor.
    /// </summary>
    internal sealed class FlybyAltitudeDialog : Form
    {
        private readonly TextBox[] boxes;
        private readonly string[] namesRu;
        private readonly Label errorLabel;

        /// <summary>Values in km, aligned with the input planet order; valid after DialogResult.OK.</summary>
        public double[] ValuesKm { get; private set; }

        public FlybyAltitudeDialog(string[] names, double[] initialKm)
        {
            if (names == null) throw new ArgumentNullException(nameof(names));
            if (initialKm == null || initialKm.Length != names.Length)
            {
                throw new ArgumentException("Массив высот должен совпадать по длине со списком планет.");
            }

            namesRu = names;
            int count = names.Length;
            boxes = new TextBox[count];

            Text = "Минимальная высота пролёта планет";
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Font;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = count + 4,
                Padding = new Padding(12, 10, 12, 10)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130f));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160f));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            Controls.Add(root);

            var note = new Label
            {
                Text = "Минимальная высота перицентра при гравитационном манёвре у планеты, км.\n"
                    + "Можно задать любое неотрицательное число; 0 — без своего ограничения.",
                AutoSize = true,
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(0, 0, 0, 8)
            };
            root.Controls.Add(note, 0, 0);
            root.SetColumnSpan(note, 3);

            for (int i = 0; i < count; i++)
            {
                var label = new Label
                {
                    Text = names[i],
                    AutoSize = true,
                    Anchor = AnchorStyles.Left,
                    Margin = new Padding(0, 6, 6, 3)
                };
                root.Controls.Add(label, 0, i + 1);

                var box = new TextBox
                {
                    Dock = DockStyle.Fill,
                    Margin = new Padding(0, 3, 6, 3),
                    Text = FormatKm(initialKm[i])
                };
                box.TextAlign = HorizontalAlignment.Right;
                boxes[i] = box;
                root.Controls.Add(box, 1, i + 1);

                var unit = new Label
                {
                    Text = "км",
                    AutoSize = true,
                    Anchor = AnchorStyles.Left,
                    Margin = new Padding(0, 6, 6, 3)
                };
                root.Controls.Add(unit, 2, i + 1);
            }

            errorLabel = new Label
            {
                Text = "",
                AutoSize = true,
                ForeColor = Color.Firebrick,
                Margin = new Padding(0, 6, 0, 2)
            };
            root.Controls.Add(errorLabel, 0, count + 1);
            root.SetColumnSpan(errorLabel, 3);

            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = false,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Padding(0, 6, 0, 0)
            };
            var cancel = new Button { Text = "Отмена", AutoSize = true, MinimumSize = new Size(88, 26), DialogResult = DialogResult.Cancel };
            var ok = new Button { Text = "OK", AutoSize = true, MinimumSize = new Size(88, 26), Margin = new Padding(6, 0, 0, 0) };
            ok.Click += OnOkClicked;
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            root.Controls.Add(buttons, 0, count + 2);
            root.SetColumnSpan(buttons, 3);

            AcceptButton = ok;
            CancelButton = cancel;
            ClientSize = new Size(420, 111 + count * 28);
        }

        private void OnOkClicked(object sender, EventArgs e)
        {
            var values = new double[boxes.Length];
            for (int i = 0; i < boxes.Length; i++)
            {
                if (!TryParseKm(boxes[i].Text, out double km))
                {
                    errorLabel.Text = "«" + namesRu[i] + "»: введите неотрицательное число (км).";
                    boxes[i].Focus();
                    boxes[i].SelectAll();
                    return;
                }

                values[i] = km;
            }

            ValuesKm = values;
            DialogResult = DialogResult.OK;
            Close();
        }

        private static bool TryParseKm(string text, out double km)
        {
            km = 0d;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim().Replace(',', '.');
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out km)
                && double.IsFinite(km) && km >= 0d;
        }

        private static string FormatKm(double km)
        {
            return km.ToString("0.######", CultureInfo.InvariantCulture);
        }
    }
}
