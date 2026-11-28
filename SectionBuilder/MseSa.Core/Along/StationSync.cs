using System;
using System.Collections.Generic;
using System.Linq;

namespace MseSa.Along
{
    /// <summary>
    /// Область коридора как её видит синхронизация станций. В Civil 3D это обёртка над BaselineRegion
    /// (AppliedAssemblies.Stations, AdditionalAppliedAssemblies, AddStation, DeleteStation).
    /// </summary>
    public interface IRegionStations
    {
        /// <summary>Все станции области, в которых строится сечение (своих и чужих).</summary>
        IList<double> AllStations();

        /// <summary>Дополнительные сечения области: пикет и метка.</summary>
        IList<KeyValuePair<double, string>> Additional();

        void Add(double station, string description);
        void Delete(double station);
    }

    /// <summary>Что сделала синхронизация. Нужна журналу и тестам.</summary>
    public sealed class SyncReport
    {
        public bool Skipped;        // набор не изменился — коридор не тронут
        public int Deleted;
        public int Added;
        public int Failed;          // AddStation отказал (станция вне области и т.п.)
        public int AlreadyThere;    // станция уже есть в области (чужая) — не дублируется
        public string LastError;
    }

    /// <summary>
    /// Запись дополнительных сечений в область коридора по схеме, выработанной в подсборках на VB.NET:
    ///
    ///  1. Свои сечения опознаются по метке (описание + имя базовой линии) — чужие не трогаются.
    ///  2. Защита от эха: набор совпал с уже записанным — ничего не делаем. Запись меняет коридор и
    ///     поднимает перестроение, а подсборка вызывается при каждом перестроении, так что без этой
    ///     проверки получился бы бесконечный цикл.
    ///  3. Набор изменился — свои старые сечения удаляются, недостающие добавляются. Станция, где
    ///     сечение уже есть (например, от другой подсборки), не дублируется.
    ///  4. Отказ на одной станции не обрывает остальные: Civil не принимает станции вне области.
    /// </summary>
    public static class StationSync
    {
        public const double Tolerance = 1e-4;

        public static SyncReport Apply(IRegionStations region, string label, IList<double> desired)
        {
            var report = new SyncReport();

            List<double> want = desired.Select(v => Math.Round(v, 4)).Distinct().OrderBy(v => v).ToList();
            List<double> have = region.Additional()
                .Where(k => string.Equals(k.Value, label, StringComparison.Ordinal))
                .Select(k => Math.Round(k.Key, 4)).OrderBy(v => v).ToList();

            if (AlongRules.SameStations(have, want, Tolerance))
            {
                report.Skipped = true;
                return report;
            }

            foreach (double station in have)
            {
                try
                {
                    region.Delete(station);
                    report.Deleted++;
                }
                catch (Exception ex)
                {
                    report.Failed++;
                    report.LastError = ex.Message;
                }
            }

            // Существующие станции читаются ПОСЛЕ удаления своих: иначе только что снятые считались бы занятыми.
            List<double> present = region.AllStations().ToList();

            foreach (double station in want)
            {
                if (present.Any(p => Math.Abs(p - station) < 1e-6))
                {
                    report.AlreadyThere++;
                    continue;
                }

                try
                {
                    region.Add(station, label);
                    report.Added++;
                    present.Add(station);
                }
                catch (Exception ex)
                {
                    report.Failed++;
                    report.LastError = ex.Message;
                }
            }

            return report;
        }

        /// <summary>
        /// Метки и желаемые наборы станций по правилам модели. Метка есть у каждого правила, даже если
        /// сечений от него сейчас нет: пустой набор снимает прежние сечения (цель убрали, профиль выровняли).
        /// </summary>
        public static Dictionary<string, List<double>> GroupByLabel(
            IEnumerable<string> ruleDescriptions, IEnumerable<StationRequest> requests, string baselineName)
        {
            var groups = new Dictionary<string, List<double>>(StringComparer.Ordinal);

            foreach (string d in ruleDescriptions)
            {
                string label = Label(d, baselineName);
                if (!groups.ContainsKey(label)) groups[label] = new List<double>();
            }

            foreach (StationRequest r in requests)
            {
                string label = Label(r.Description, baselineName);
                List<double> list;
                if (!groups.TryGetValue(label, out list)) { list = new List<double>(); groups[label] = list; }
                list.Add(r.Station);
            }

            return groups;
        }

        /// <summary>Метка в коридоре: описание правила и имя базовой линии, как у подсборок на VB.NET.</summary>
        public static string Label(string description, string baselineName)
        {
            return description + " " + baselineName;
        }
    }
}
