using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using AcAp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace Civil3D_commands.Quantities
{
    /// <summary>
    /// Окно сбора материалов: коэффициенты перекрытия по материалам (поперечный — к линии
    /// в сечении, продольный — к линии вдоль коридора) и что выдать: подробные таблицы
    /// под профилем, сводную таблицу, файл Excel. У объёмных материалов коэффициентов нет.
    /// Показывается через <c>AcAp.ShowModalDialog</c> — так окно принадлежит AutoCAD.
    /// </summary>
    internal sealed class QuantityDialog
    {
        public bool Detailed = true;
        public bool Summary;
        public bool Excel;

        /// <summary>Показать. false — отказ. Коэффициенты пишутся в <paramref name="k"/>.</summary>
        public bool Show(string corridorName, IEnumerable<QtyMaterial> materials, QtyCoefficients k)
        {
            using (var form = new Form())
            using (var grid = new DataGridView())
            {
                form.Text = MseLoc.F("Materials: {0}", corridorName);
                form.StartPosition = FormStartPosition.CenterParent;
                form.Size = new Size(620, 460);
                form.MinimumSize = new Size(480, 320);
                form.ShowInTaskbar = false;
                form.MinimizeBox = false;
                form.MaximizeBox = false;

                var caption = new Label
                {
                    Dock = DockStyle.Top,
                    Height = 36,
                    Padding = new Padding(6, 4, 6, 0),
                    Text = MseLoc.T("Overlap coefficients. Cross - for the line in the corridor section, along - for the line along the corridor. Volumes have no coefficients.")
                };

                grid.Dock = DockStyle.Fill;
                grid.AllowUserToAddRows = false;
                grid.AllowUserToDeleteRows = false;
                grid.RowHeadersVisible = false;
                grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
                grid.SelectionMode = DataGridViewSelectionMode.CellSelect;
                grid.Columns.Add("mat", MseLoc.T("Material"));
                grid.Columns.Add("kind", MseLoc.T("Unit"));
                grid.Columns.Add("cross", MseLoc.T("Cross coefficient"));
                grid.Columns.Add("along", MseLoc.T("Along coefficient"));
                grid.Columns[0].ReadOnly = true;
                grid.Columns[1].ReadOnly = true;
                grid.Columns[0].FillWeight = 160;
                grid.Columns[1].FillWeight = 50;

                foreach (QtyMaterial m in materials)
                {
                    int i = grid.Rows.Add(m.Name, m.Unit,
                        m.Kind == QtyKind.Area ? Fmt(k.Cross(m.Name)) : "-",
                        m.Kind == QtyKind.Volume ? "-" : Fmt(k.Along(m.Name)));
                    grid.Rows[i].Tag = m;
                    if (m.Kind != QtyKind.Area) grid.Rows[i].Cells[2].ReadOnly = true;
                    if (m.Kind == QtyKind.Volume) grid.Rows[i].Cells[3].ReadOnly = true;
                    if (m.Kind != QtyKind.Area) grid.Rows[i].Cells[2].Style.BackColor = SystemColors.Control;
                    if (m.Kind == QtyKind.Volume) grid.Rows[i].Cells[3].Style.BackColor = SystemColors.Control;
                }

                var bottom = new Panel { Dock = DockStyle.Bottom, Height = 70 };
                var cbDetailed = new CheckBox { Text = MseLoc.T("Detailed tables under the profile (by region)"), Checked = Detailed, Left = 8, Top = 6, Width = 380 };
                var cbSummary = new CheckBox { Text = MseLoc.T("Summary table of the corridor"), Checked = Summary, Left = 8, Top = 26, Width = 380 };
                var cbExcel = new CheckBox { Text = MseLoc.T("Export to Excel"), Checked = Excel, Left = 8, Top = 46, Width = 380 };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
                var cancel = new Button { Text = MseLoc.T("Cancel"), DialogResult = DialogResult.Cancel, Width = 90, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
                ok.Location = new Point(bottom.Width - 200, 38);
                cancel.Location = new Point(bottom.Width - 100, 38);
                bottom.Controls.AddRange(new Control[] { cbDetailed, cbSummary, cbExcel, ok, cancel });
                bottom.Resize += (s, e) =>
                {
                    ok.Location = new Point(bottom.Width - 200, 38);
                    cancel.Location = new Point(bottom.Width - 100, 38);
                };

                form.Controls.Add(grid);
                form.Controls.Add(caption);
                form.Controls.Add(bottom);
                form.AcceptButton = ok;
                form.CancelButton = cancel;

                // Проверка чисел до закрытия: неверное значение не должно молча стать единицей.
                form.FormClosing += (s, e) =>
                {
                    if (form.DialogResult != DialogResult.OK) return;
                    grid.EndEdit();
                    foreach (DataGridViewRow row in grid.Rows)
                    {
                        var m = (QtyMaterial)row.Tag;
                        for (int c = 2; c <= 3; c++)
                        {
                            if (row.Cells[c].ReadOnly) continue;
                            double v;
                            if (!TryNum(Convert.ToString(row.Cells[c].Value), out v) || v <= 0)
                            {
                                MessageBox.Show(form, MseLoc.F("Coefficient of \"{0}\" must be a positive number.", m.Name),
                                    form.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                                grid.CurrentCell = row.Cells[c];
                                e.Cancel = true;
                                return;
                            }
                        }
                    }
                };

                if (AcAp.ShowModalDialog(form) != DialogResult.OK) return false;

                foreach (DataGridViewRow row in grid.Rows)
                {
                    var m = (QtyMaterial)row.Tag;
                    if (m.Kind == QtyKind.Volume) continue;
                    double cross = k.Cross(m.Name), along;
                    if (m.Kind == QtyKind.Area) TryNum(Convert.ToString(row.Cells[2].Value), out cross);
                    TryNum(Convert.ToString(row.Cells[3].Value), out along);
                    k.Set(m.Name, cross, along);
                }

                Detailed = cbDetailed.Checked;
                Summary = cbSummary.Checked;
                Excel = cbExcel.Checked;
                return true;
            }
        }

        private static string Fmt(double v) => v.ToString("0.###", CultureInfo.CurrentCulture);

        /// <summary>Число и с запятой, и с точкой — как ни набери.</summary>
        private static bool TryNum(string s, out double v)
        {
            s = (s ?? "").Trim().Replace(',', '.');
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }
    }
}
