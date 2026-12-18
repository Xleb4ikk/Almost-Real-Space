using System;
using System.Collections;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GravityStand.Win
{
    /// <summary>
    /// Explorer-style column sorting for a WinForms ListView in Details view:
    /// click a header once to sort ascending by that column, click it again to reverse;
    /// numeric columns compare as numbers (not strings), the date column can compare by
    /// the epoch seconds stored in ListViewItem.Tag, and the active header shows a sort arrow.
    /// </summary>
    internal sealed class ListViewTableSorter
    {
        private readonly ListView list;
        private readonly bool[] numericColumns;
        private readonly bool dateColumnByTag;
        private readonly ColumnComparer comparer;
        private int column;
        private bool ascending = true;

        public ListViewTableSorter(ListView list, bool[] numericColumns, bool dateColumnByTag = false)
        {
            this.list = list ?? throw new ArgumentNullException(nameof(list));
            this.numericColumns = numericColumns ?? new bool[0];
            this.dateColumnByTag = dateColumnByTag;
            comparer = new ColumnComparer(this);
            list.ListViewItemSorter = comparer;
            list.ColumnClick += OnColumnClick;
            list.HandleCreated += (s, e) =>
            {
                Apply();
                // The native header child may not exist yet in HandleCreated; draw the
                // initial arrow once the message loop has finished creating the control.
                if (list.IsHandleCreated && !list.IsDisposed)
                {
                    try { list.BeginInvoke(new Action(Apply)); }
                    catch (InvalidOperationException) { }
                }
            };
        }

        public int Column => column;
        public bool Ascending => ascending;

        /// <summary>Sets the active column/direction without toggling and re-applies the sort.</summary>
        public void Reset(int columnIndex, bool ascendingDirection = true)
        {
            column = Math.Max(0, columnIndex);
            ascending = ascendingDirection;
            Apply();
        }

        /// <summary>Re-applies the current sort (after the items or columns were rebuilt).</summary>
        public void ApplyCurrent()
        {
            Apply();
        }

        private void OnColumnClick(object sender, ColumnClickEventArgs e)
        {
            if (e.Column < 0 || e.Column >= list.Columns.Count) return;
            if (e.Column == column)
            {
                ascending = !ascending;
            }
            else
            {
                column = e.Column;
                ascending = true;
            }

            Apply();
        }

        private void Apply()
        {
            if (list.IsDisposed) return;
            comparer.Column = column;
            comparer.Ascending = ascending;
            if (!list.IsHandleCreated) return;
            if (list.Items.Count > 1) list.Sort();
            HeaderSortArrows.Show(list, column, ascending);
        }

        private bool IsNumeric(int col)
        {
            if (col < 0) return false;
            if (col == 0 && dateColumnByTag) return true;
            return col < numericColumns.Length && numericColumns[col];
        }

        private static string CellText(ListViewItem item, int col)
        {
            if (item == null || col < 0 || col >= item.SubItems.Count) return "";
            return item.SubItems[col].Text ?? "";
        }

        private double CellNumber(ListViewItem item, int col)
        {
            if (col == 0 && dateColumnByTag)
            {
                if (item.Tag is double seconds) return seconds;
                if (item.Tag is float f) return f;
                if (item.Tag is long l) return l;
                if (item.Tag is int i) return i;
            }

            return ParseNumber(CellText(item, col));
        }

        internal static double ParseNumber(string s)
        {
            if (string.IsNullOrEmpty(s)) return double.NaN;
            s = s.Trim().Replace('\u00A0', ' ');
            if (s.Length == 0 || s == "—" || s == "–" || s == "-") return double.NaN;

            // Strip unit suffixes shown in some cells ("км", "м/с").
            if (s.EndsWith(" км/с", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 5);
            else if (s.EndsWith(" м/с", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            else if (s.EndsWith(" км", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 3);
            s = s.Trim();

            return double.TryParse(s, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double v)
                ? v
                : double.NaN;
        }

        private int CompareColumns(ListViewItem a, ListViewItem b, int col)
        {
            if (IsNumeric(col))
            {
                double da = CellNumber(a, col);
                double db = CellNumber(b, col);
                bool na = double.IsNaN(da), nb = double.IsNaN(db);
                if (na && nb) return 0;
                if (na) return 1;  // missing values at the bottom in both directions
                if (nb) return -1;
                return da.CompareTo(db);
            }

            string sa = CellText(a, col);
            string sb = CellText(b, col);
            int c = string.Compare(sa, sb, StringComparison.CurrentCultureIgnoreCase);
            return c != 0 ? c : string.CompareOrdinal(sa, sb);
        }

        private sealed class ColumnComparer : IComparer
        {
            private readonly ListViewTableSorter owner;
            public int Column;
            public bool Ascending = true;

            public ColumnComparer(ListViewTableSorter owner)
            {
                this.owner = owner;
            }

            public int Compare(object x, object y)
            {
                var a = x as ListViewItem;
                var b = y as ListViewItem;
                if (ReferenceEquals(a, b)) return 0;
                if (a == null) return -1;
                if (b == null) return 1;

                int col = Math.Max(0, Column);
                if (owner.IsNumeric(col))
                {
                    double da = owner.CellNumber(a, col);
                    double db = owner.CellNumber(b, col);
                    bool na = double.IsNaN(da), nb = double.IsNaN(db);
                    if (na || nb)
                    {
                        if (na && nb) return 0;
                        return na ? 1 : -1;  // missing values always at the bottom
                    }
                }

                int c = owner.CompareColumns(a, b, col);
                if (c == 0 && col != 0) c = owner.CompareColumns(a, b, 0);
                return Ascending ? c : -c;
            }
        }
    }

    /// <summary>Native header sort arrow (HDF_SORTUP / HDF_SORTDOWN) via comctl32 header messages.</summary>
    internal static class HeaderSortArrows
    {
        private const int LvmGetHeader = 0x101F;
        private const int HdmGetItemW = 0x120B;
        private const int HdmSetItemW = 0x120C;
        private const int HdiFormat = 0x0004;
        private const int HdfSortUp = 0x0400;
        private const int HdfSortDown = 0x0200;

        [StructLayout(LayoutKind.Sequential)]
        private struct HdItem
        {
            public uint mask;
            public int cxy;
            public IntPtr pszText;
            public IntPtr hbm;
            public int cchTextMax;
            public int fmt;
            public IntPtr lParam;
            public int iImage;
            public int iOrder;
            public uint type;
            public IntPtr pvFilter;
            public uint state;
        }

        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern IntPtr SendItemMessage(IntPtr hWnd, int msg, IntPtr wParam, ref HdItem lParam);

        public static void Show(ListView list, int column, bool ascending)
        {
            if (list == null || !list.IsHandleCreated || list.Columns.Count == 0) return;
            IntPtr header = SendMessage(list.Handle, LvmGetHeader, IntPtr.Zero, IntPtr.Zero);
            if (header == IntPtr.Zero) return;

            for (int i = 0; i < list.Columns.Count; i++)
            {
                var item = new HdItem { mask = HdiFormat };
                if (SendItemMessage(header, HdmGetItemW, (IntPtr)i, ref item) == IntPtr.Zero) continue;
                int fmt = item.fmt & ~(HdfSortUp | HdfSortDown);
                if (i == column) fmt |= ascending ? HdfSortUp : HdfSortDown;
                if (fmt == item.fmt) continue;
                item.mask = HdiFormat;
                item.fmt = fmt;
                SendItemMessage(header, HdmSetItemW, (IntPtr)i, ref item);
            }
        }
    }
}
