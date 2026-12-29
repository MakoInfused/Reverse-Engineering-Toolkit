using System;
using System.Collections.Generic;
using System.Linq;

namespace HexTools.Core
{
    public sealed class TableColumn
    {
        public string Name { get; set; } = "";
        public int Offset { get; set; }
        public int Length { get; set; } = 1;
        public long Maximum { get; set; } = long.MaxValue;

        /// <summary>
        /// The ROM stores the gain since the previous row, and the table shows the running total.
        /// The first row is always stored as a total.
        /// </summary>
        public bool IsRunningTotal { get; set; }

        /// <summary>The last row is stored as a total too, unless it is 0.</summary>
        public bool LastRowIsTotal { get; set; }
    }

    /// <summary>Exceptions for tables whose layout differs between records.</summary>
    public interface ITableRules
    {
        bool IsDisabled(int record);
        int ExtraRows(int record);

        /// <summary>The row to show first.</summary>
        int FirstRow(int record);

        /// <summary>True when running total columns store a total in this row.</summary>
        bool IsTotal(int record, int row);
    }

    public sealed class TableRow
    {
        internal TableRow(int index, int columns)
        {
            Index = index;
            Values = new long[columns];
            Bases = new long[columns];
        }

        public int Index { get; }
        public int Number => Index + 1;
        public long[] Values { get; }

        /// <summary>The part of each value which comes from the previous row.</summary>
        internal long[] Bases { get; }
        public long this[int column] => Values[column];
    }

    /// <summary>Rows of numbers.</summary>
    public sealed class TableField : RomField
    {
        private const int MaximumRows = 1000;

        public IList<TableColumn> Columns { get; } = new List<TableColumn>();

        /// <summary>Bytes per row.</summary>
        public int RowLength { get; set; } = 1;

        /// <summary>The table starts at the offset of the selected record.</summary>
        public bool UsesRecordOffset { get; set; }

        public CountMode CountMode { get; set; }

        /// <summary>The number of rows, or where to find it, depending on <see cref="CountMode"/>.</summary>
        public int Count { get; set; }

        public ITableRules Rules { get; set; }
        public IReadOnlyList<TableRow> Rows { get; private set; } = new TableRow[0];
        public bool IsDisabled { get; private set; }
        public int FirstRow { get; private set; }

        protected override int FindAddress() => Context.BaseAddress() + Offset + (UsesRecordOffset ? Context.Selector?.RecordOffset ?? 0 : 0);

        protected override void ReadValue()
        {
            Rows = new TableRow[0];
            int record = Context.Record;
            IsDisabled = Rules?.IsDisabled(record) ?? false;
            FirstRow = Rules?.FirstRow(record) ?? 0;
            if (IsDisabled) return;

            int count = Math.Min(Math.Max(ReadCount() + (Rules?.ExtraRows(record) ?? 0), 1), MaximumRows);
            var rows = new List<TableRow>(count);
            for (int r = 0; r < count; r++)
            {
                var row = new TableRow(r, Columns.Count);
                for (int c = 0; c < Columns.Count; c++)
                {
                    var column = Columns[c];
                    long stored = HexConvert.ReadNumber(Rom.Read(Address + r * RowLength + column.Offset, column.Length), Endian.Little);
                    bool gain = column.IsRunningTotal && r > 0
                        && !(column.LastRowIsTotal && r == count - 1 && stored != 0)
                        && !(Rules?.IsTotal(record, r) ?? false);
                    row.Bases[c] = gain ? rows[r - 1].Values[c] : 0;
                    row.Values[c] = row.Bases[c] + stored;
                }
                rows.Add(row);
            }
            Rows = rows;
        }

        private int ReadCount()
        {
            switch (CountMode)
            {
                case CountMode.Pointer:
                    return Rom.Read(Context.BaseAddress() + Count, 1)[0];
                case CountMode.Indexed:
                    return Rom.Read(Context.BaseAddress() + Count + Context.Record, 1)[0];
                case CountMode.Terminated:
                    int end = Rom.Find(Address, 0xFF);
                    return end < 0 ? 0 : (end - Address) / RowLength;
                default:
                    return Count;
            }
        }

        /// <summary>Smallest and largest value which can be stored in a cell.</summary>
        public Tuple<long, long> Range(int row, int column)
        {
            long floor = Rows[row].Bases[column];
            return Tuple.Create(floor, Math.Min(Columns[column].Maximum, floor + HexConvert.MaxValue(Columns[column].Length)));
        }

        /// <summary>Writes a cell and reloads the table, because later rows can depend on it.</summary>
        public bool SetValue(int row, int column, long value)
        {
            if (!IsAvailable || row < 0 || row >= Rows.Count) return false;
            var range = Range(row, column);
            if (value < range.Item1 || value > range.Item2)
            {
                Error = $"{Columns[column].Name} has to be between {range.Item1:N0} and {range.Item2:N0} here.";
                return false;
            }
            if (value == Rows[row][column]) return true;

            string name = Name;
            Name = $"{name} {Columns[column].Name} {Rows[row].Number}".Trim();
            try
            {
                var bytes = HexConvert.WriteNumber(value - range.Item1, Columns[column].Length, Endian.Little);
                if (!WriteBytes(Address + row * RowLength + Columns[column].Offset, bytes)) return false;
            }
            finally { Name = name; }
            Load();
            return true;
        }
    }
}
