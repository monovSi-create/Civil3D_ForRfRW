using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Civil3D_commands.Shared;

namespace Civil3D_commands.Quantities
{
    /// <summary>Коэффициенты перекрытия по материалам: поперечный (к линии в сечении) и продольный.</summary>
    public sealed class QtyCoefficients
    {
        private readonly Dictionary<string, double[]> _byName =
            new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);

        public double Cross(string material) { double[] v; return _byName.TryGetValue(material, out v) ? v[0] : 1.0; }
        public double Along(string material) { double[] v; return _byName.TryGetValue(material, out v) ? v[1] : 1.0; }

        public void Set(string material, double cross, double along) { _byName[material] = new[] { cross, along }; }

        public IEnumerable<KeyValuePair<string, double[]>> All => _byName;
    }

    /// <summary>
    /// Данные подсчёта в чертеже: словарь NOD <c>RW_Quantities</c> с Xrecord
    /// <c>Coefficients</c> (материал, поперечный, продольный — тройками) и <c>Tables</c>
    /// (хэндлы таблиц, которые обновляются при изменении коридора). Каждая таблица,
    /// кроме того, помечена XData <c>RW_QTYTABLE</c>: вид, коридор, область.
    /// Префикс RW_ — как у всех ключей, которые живут в чертежах.
    /// </summary>
    public static class QuantityStore
    {
        public const string DictName = "RW_Quantities";
        public const string XApp = "RW_QTYTABLE";
        private const string CoefKey = "Coefficients";
        private const string TablesKey = "Tables";

        /// <summary>Подробная таблица области.</summary>
        public const string KindDetailed = "D";
        /// <summary>Сводная таблица коридора.</summary>
        public const string KindSummary = "S";

        // ------------------------------------------------------------------
        //  Коэффициенты
        // ------------------------------------------------------------------

        public static QtyCoefficients LoadCoefficients(Transaction tr, Database db)
        {
            var k = new QtyCoefficients();
            Xrecord xr = GetXrecord(tr, db, CoefKey, false);
            if (xr?.Data == null) return k;

            TypedValue[] v = xr.Data.AsArray();
            for (int i = 0; i + 2 < v.Length; i += 3)
            {
                try { k.Set(Convert.ToString(v[i].Value), Convert.ToDouble(v[i + 1].Value), Convert.ToDouble(v[i + 2].Value)); }
                catch (System.Exception) { }
            }
            return k;
        }

        public static void SaveCoefficients(Transaction tr, Database db, QtyCoefficients k)
        {
            var values = new List<TypedValue>();
            foreach (var kv in k.All)
            {
                values.Add(new TypedValue((int)DxfCode.Text, kv.Key));
                values.Add(new TypedValue((int)DxfCode.Real, kv.Value[0]));
                values.Add(new TypedValue((int)DxfCode.Real, kv.Value[1]));
            }
            Xrecord xr = GetXrecord(tr, db, CoefKey, true);
            xr.Data = values.Count > 0 ? new ResultBuffer(values.ToArray()) : null;
        }

        // ------------------------------------------------------------------
        //  Источник сечений по коридорам: пары (коридор, группа линий выборки).
        //  Пустой хэндл группы — сечения коридора. По нему же считают обновления таблиц.
        // ------------------------------------------------------------------

        private const string SourceKey = "Sources";

        /// <summary>Признак «длина по пикетам трассы» после хэндла группы: "&lt;хэндл&gt;|stations".</summary>
        private const string ByStationsSuffix = "|stations";

        public static Handle LoadSource(Transaction tr, Database db, Handle corridor)
        {
            bool byStations;
            return LoadSource(tr, db, corridor, out byStations);
        }

        /// <param name="byStations">Продольная длина плоских материалов — по пикетам трассы, а не по точкам quantityLength.</param>
        public static Handle LoadSource(Transaction tr, Database db, Handle corridor, out bool byStations)
        {
            byStations = false;
            Xrecord xr = GetXrecord(tr, db, SourceKey, false);
            if (xr?.Data == null) return new Handle(0);

            TypedValue[] v = xr.Data.AsArray();
            for (int i = 0; i + 1 < v.Length; i += 2)
                if (MseHandles.Parse(Convert.ToString(v[i].Value)) == corridor)
                {
                    string value = Convert.ToString(v[i + 1].Value) ?? "";
                    if (value.EndsWith(ByStationsSuffix, StringComparison.Ordinal))
                    {
                        byStations = true;
                        value = value.Substring(0, value.Length - ByStationsSuffix.Length);
                    }
                    return MseHandles.Parse(value);
                }
            return new Handle(0);
        }

        /// <summary>Выбирался ли источник для коридора вообще (в том числе «сечения коридора»).</summary>
        public static bool HasSource(Transaction tr, Database db, Handle corridor)
        {
            Xrecord xr = GetXrecord(tr, db, SourceKey, false);
            if (xr?.Data == null) return false;
            TypedValue[] v = xr.Data.AsArray();
            for (int i = 0; i + 1 < v.Length; i += 2)
                if (MseHandles.Parse(Convert.ToString(v[i].Value)) == corridor) return true;
            return false;
        }

        public static void SaveSource(Transaction tr, Database db, Handle corridor, Handle group, bool byStations = false)
        {
            var map = new List<KeyValuePair<string, string>>();
            Xrecord xr = GetXrecord(tr, db, SourceKey, true);
            if (xr.Data != null)
            {
                TypedValue[] v = xr.Data.AsArray();
                for (int i = 0; i + 1 < v.Length; i += 2)
                    map.Add(new KeyValuePair<string, string>(Convert.ToString(v[i].Value), Convert.ToString(v[i + 1].Value)));
            }

            string key = MseHandles.ToText(corridor);
            map.RemoveAll(p => p.Key == key);
            map.Add(new KeyValuePair<string, string>(key, group.Value == 0 ? "" :
                MseHandles.ToText(group) + (byStations ? ByStationsSuffix : "")));

            var values = new List<TypedValue>();
            foreach (var p in map)
            {
                values.Add(new TypedValue((int)DxfCode.Text, p.Key));
                values.Add(new TypedValue((int)DxfCode.Text, p.Value));
            }
            xr.Data = new ResultBuffer(values.ToArray());
        }

        // ------------------------------------------------------------------
        //  Реестр таблиц
        // ------------------------------------------------------------------

        public static List<Handle> LoadTables(Transaction tr, Database db)
        {
            var list = new List<Handle>();
            Xrecord xr = GetXrecord(tr, db, TablesKey, false);
            if (xr?.Data == null) return list;

            foreach (TypedValue tv in xr.Data)
            {
                Handle h = MseHandles.Parse(Convert.ToString(tv.Value));
                if (h.Value != 0) list.Add(h);
            }
            return list;
        }

        public static void SaveTables(Transaction tr, Database db, IEnumerable<Handle> handles)
        {
            var values = new List<TypedValue>();
            foreach (Handle h in handles)
                values.Add(new TypedValue((int)DxfCode.Text, MseHandles.ToText(h)));

            Xrecord xr = GetXrecord(tr, db, TablesKey, true);
            xr.Data = values.Count > 0 ? new ResultBuffer(values.ToArray()) : null;
        }

        public static void RegisterTable(Transaction tr, Database db, Handle h)
        {
            List<Handle> list = LoadTables(tr, db);
            if (!list.Contains(h)) list.Add(h);
            SaveTables(tr, db, list);
        }

        // ------------------------------------------------------------------
        //  Метка таблицы
        // ------------------------------------------------------------------

        public sealed class TableTag
        {
            public string Kind;
            public Handle Corridor;
            public Guid Region;
        }

        public static void Tag(Transaction tr, Database db, Entity table, TableTag tag)
        {
            var rat = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (!rat.Has(XApp))
            {
                rat.UpgradeOpen();
                var rec = new RegAppTableRecord { Name = XApp };
                rat.Add(rec);
                tr.AddNewlyCreatedDBObject(rec, true);
            }

            table.XData = new ResultBuffer(
                new TypedValue((int)DxfCode.ExtendedDataRegAppName, XApp),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, tag.Kind),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, MseHandles.ToText(tag.Corridor)),
                new TypedValue((int)DxfCode.ExtendedDataAsciiString, tag.Region == Guid.Empty ? "" : tag.Region.ToString("N")));
        }

        public static TableTag ReadTag(Entity table)
        {
            if (table == null) return null;
            try
            {
                ResultBuffer rb = table.GetXDataForApplication(XApp);
                if (rb == null) return null;

                var s = new List<string>();
                foreach (TypedValue tv in rb)
                    if (tv.TypeCode == (int)DxfCode.ExtendedDataAsciiString) s.Add(Convert.ToString(tv.Value));
                if (s.Count < 2) return null;

                Guid g = Guid.Empty;
                if (s.Count > 2 && s[2].Length > 0) Guid.TryParseExact(s[2], "N", out g);
                return new TableTag { Kind = s[0], Corridor = MseHandles.Parse(s[1]), Region = g };
            }
            catch (System.Exception) { return null; }
        }

        // ------------------------------------------------------------------

        private static Xrecord GetXrecord(Transaction tr, Database db, string key, bool create)
        {
            var nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
            DBDictionary dict;
            if (nod.Contains(DictName))
                dict = (DBDictionary)tr.GetObject(nod.GetAt(DictName), create ? OpenMode.ForWrite : OpenMode.ForRead);
            else
            {
                if (!create) return null;
                nod.UpgradeOpen();
                dict = new DBDictionary();
                nod.SetAt(DictName, dict);
                tr.AddNewlyCreatedDBObject(dict, true);
            }

            if (dict.Contains(key))
                return (Xrecord)tr.GetObject(dict.GetAt(key), create ? OpenMode.ForWrite : OpenMode.ForRead);

            if (!create) return null;
            var xr = new Xrecord();
            dict.SetAt(key, xr);
            tr.AddNewlyCreatedDBObject(xr, true);
            return xr;
        }
    }
}
