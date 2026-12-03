using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Text;

namespace Civil3D_commands.Quantities
{
    /// <summary>
    /// Минимальная запись .xlsx (Office Open XML) без внешних библиотек: книга, листы,
    /// строки со строковыми и числовыми ячейками, жирный стиль для заголовков.
    /// Строки пишутся inline (без sharedStrings) — Excel это принимает.
    /// </summary>
    public sealed class XlsxWriter
    {
        /// <summary>Ячейка: строка или число; Bold — жирный шрифт.</summary>
        public sealed class XCell
        {
            public string Text;
            public double? Number;
            public bool Bold;

            public static XCell S(string text, bool bold = false) => new XCell { Text = text ?? "", Bold = bold };
            public static XCell N(double value, bool bold = false) => new XCell { Number = value, Bold = bold };
        }

        private sealed class Sheet
        {
            public string Name;
            public List<XCell[]> Rows = new List<XCell[]>();
        }

        private readonly List<Sheet> _sheets = new List<Sheet>();

        /// <summary>Добавить лист. Имя приводится к правилам Excel (31 символ, без []:*?/\, уникально).</summary>
        public void AddSheet(string name, List<XCell[]> rows)
        {
            _sheets.Add(new Sheet { Name = UniqueName(name), Rows = rows });
        }

        private string UniqueName(string name)
        {
            var sb = new StringBuilder();
            foreach (char ch in name ?? "Sheet") sb.Append("[]:*?/\\".IndexOf(ch) >= 0 ? '_' : ch);
            string baseName = sb.ToString().Trim('\'', ' ');
            if (baseName.Length == 0) baseName = "Sheet";
            if (baseName.Length > 31) baseName = baseName.Substring(0, 31);

            string n = baseName;
            for (int i = 2; _sheets.Any(s => string.Equals(s.Name, n, StringComparison.OrdinalIgnoreCase)); i++)
            {
                string suffix = " (" + i + ")";
                n = (baseName.Length + suffix.Length > 31 ? baseName.Substring(0, 31 - suffix.Length) : baseName) + suffix;
            }
            return n;
        }

        public void Save(string path)
        {
            if (_sheets.Count == 0) AddSheet("Sheet1", new List<XCell[]>());

            string tmp = path + ".tmp";
            if (File.Exists(tmp)) File.Delete(tmp);

            using (var fs = new FileStream(tmp, FileMode.CreateNew))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                Put(zip, "[Content_Types].xml", ContentTypes());
                Put(zip, "_rels/.rels",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                    "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                    "</Relationships>");
                Put(zip, "xl/workbook.xml", Workbook());
                Put(zip, "xl/_rels/workbook.xml.rels", WorkbookRels());
                Put(zip, "xl/styles.xml", Styles());
                for (int i = 0; i < _sheets.Count; i++)
                    Put(zip, "xl/worksheets/sheet" + (i + 1) + ".xml", SheetXml(_sheets[i]));
            }

            // Подмена только после успешной записи: файл, открытый в Excel, даст понятную ошибку,
            // а не наполовину записанную книгу.
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        private static void Put(ZipArchive zip, string name, string xml)
        {
            ZipArchiveEntry e = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false)))
                w.Write(xml);
        }

        private string ContentTypes()
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
            sb.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
            sb.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
            sb.Append("<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>");
            sb.Append("<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
            for (int i = 0; i < _sheets.Count; i++)
                sb.Append("<Override PartName=\"/xl/worksheets/sheet" + (i + 1) +
                          ".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
            sb.Append("</Types>");
            return sb.ToString();
        }

        private string Workbook()
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" " +
                      "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>");
            for (int i = 0; i < _sheets.Count; i++)
                sb.Append("<sheet name=\"" + Esc(_sheets[i].Name) + "\" sheetId=\"" + (i + 1) + "\" r:id=\"rId" + (i + 1) + "\"/>");
            sb.Append("</sheets></workbook>");
            return sb.ToString();
        }

        private string WorkbookRels()
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
            for (int i = 0; i < _sheets.Count; i++)
                sb.Append("<Relationship Id=\"rId" + (i + 1) + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet" + (i + 1) + ".xml\"/>");
            sb.Append("<Relationship Id=\"rId" + (_sheets.Count + 1) + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>");
            sb.Append("</Relationships>");
            return sb.ToString();
        }

        private static string Styles()
        {
            // Стиль 0 — обычный, 1 — жирный, 2 — число 0.00, 3 — жирное число 0.00.
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                   "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
                   "<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font>" +
                   "<font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>" +
                   "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>" +
                   "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
                   "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
                   "<cellXfs count=\"4\">" +
                   "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
                   "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
                   "<xf numFmtId=\"2\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
                   "<xf numFmtId=\"2\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyNumberFormat=\"1\"/>" +
                   "</cellXfs>" +
                   "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>" +
                   "</styleSheet>";
        }

        private static string SheetXml(Sheet sheet)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");

            int cols = sheet.Rows.Count == 0 ? 0 : sheet.Rows.Max(r => r.Length);
            if (cols > 0)
            {
                sb.Append("<cols>");
                for (int c = 0; c < cols; c++)
                {
                    int w = sheet.Rows.Max(r => c < r.Length && r[c] != null
                        ? (r[c].Number.HasValue ? 12 : (r[c].Text ?? "").Length) : 0);
                    sb.Append("<col min=\"" + (c + 1) + "\" max=\"" + (c + 1) + "\" width=\"" +
                              Math.Min(60, Math.Max(10, w + 2)).ToString(CultureInfo.InvariantCulture) + "\" customWidth=\"1\"/>");
                }
                sb.Append("</cols>");
            }

            sb.Append("<sheetData>");
            for (int r = 0; r < sheet.Rows.Count; r++)
            {
                sb.Append("<row r=\"" + (r + 1) + "\">");
                XCell[] row = sheet.Rows[r];
                for (int c = 0; c < row.Length; c++)
                {
                    XCell cell = row[c];
                    if (cell == null) continue;
                    string refName = ColName(c) + (r + 1);
                    if (cell.Number.HasValue)
                    {
                        sb.Append("<c r=\"" + refName + "\" s=\"" + (cell.Bold ? 3 : 2) + "\"><v>" +
                                  cell.Number.Value.ToString("R", CultureInfo.InvariantCulture) + "</v></c>");
                    }
                    else
                    {
                        sb.Append("<c r=\"" + refName + "\" t=\"inlineStr\"" + (cell.Bold ? " s=\"1\"" : "") +
                                  "><is><t xml:space=\"preserve\">" + Esc(cell.Text) + "</t></is></c>");
                    }
                }
                sb.Append("</row>");
            }
            sb.Append("</sheetData></worksheet>");
            return sb.ToString();
        }

        private static string ColName(int index)
        {
            string s = "";
            for (int n = index + 1; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s;
            return s;
        }

        private static string Esc(string s) => SecurityElement.Escape(s ?? "") ?? "";
    }
}
