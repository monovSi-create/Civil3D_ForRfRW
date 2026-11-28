using System;
using System.Collections.Generic;
using System.Linq;
using MseSa.Along;
using MseSa.Model;
using MseSa.Templates;

namespace MseSa.CoreTests
{
    /// <summary>Область коридора для проверки синхронизации станций: список станций и счётчики вызовов.</summary>
    internal sealed class FakeRegion : IRegionStations
    {
        public readonly List<double> Stations = new List<double>();
        public readonly List<KeyValuePair<double, string>> Extra = new List<KeyValuePair<double, string>>();
        public int Adds, Deletes;
        public Func<double, bool> Refuse = s => false;   // Civil не принимает станции вне области

        public IList<double> AllStations() { return Stations.ToList(); }
        public IList<KeyValuePair<double, string>> Additional() { return Extra.ToList(); }

        public void Add(double station, string description)
        {
            if (Refuse(station)) throw new InvalidOperationException("станция " + station + " вне области");
            Stations.Add(station);
            Extra.Add(new KeyValuePair<double, string>(station, description));
            Adds++;
        }

        public void Delete(double station)
        {
            Stations.RemoveAll(s => Math.Abs(s - station) < 1e-6);
            Extra.RemoveAll(k => Math.Abs(k.Key - station) < 1e-6);
            Deletes++;
        }
    }

    internal static class StationSyncTests
    {
        public static void Run(Action<bool, string> check, Action<double, double, string> near)
        {
            const string label = "скачок засыпки BL-1";

            // Пустая область: все станции записываются.
            var region = new FakeRegion();
            SyncReport r = StationSync.Apply(region, label, new[] { 5.0, 10.0, 15.0 });
            check(r.Added == 3 && r.Deleted == 0 && !r.Skipped, "пустая область: добавлено 3");
            check(region.Extra.All(k => k.Value == label), "сечения помечены меткой");

            // Защита от эха: тот же набор — ничего не делаем, коридор не трогаем.
            region.Adds = 0; region.Deletes = 0;
            r = StationSync.Apply(region, label, new[] { 15.0, 5.0, 10.00005 });
            check(r.Skipped && region.Adds == 0 && region.Deletes == 0, "тот же набор (в пределах допуска): коридор не тронут");

            // Набор изменился: свои старые снимаются, новые добавляются.
            r = StationSync.Apply(region, label, new[] { 5.0, 10.0, 20.0 });
            check(!r.Skipped && r.Deleted == 3 && r.Added == 3, "набор изменился: снято 3, добавлено 3");
            check(region.Stations.OrderBy(s => s).SequenceEqual(new[] { 5.0, 10.0, 20.0 }), "в области ровно новый набор");

            // Пустой набор снимает прежние сечения.
            r = StationSync.Apply(region, label, new double[0]);
            check(r.Deleted == 3 && region.Stations.Count == 0, "пустой набор снимает свои сечения");

            // Чужие сечения не трогаются, и на их станции своё не дублируется.
            var shared = new FakeRegion();
            shared.Stations.Add(10.0);
            shared.Extra.Add(new KeyValuePair<double, string>(10.0, "чужая метка"));
            shared.Stations.Add(0.0);                         // обычная станция области
            r = StationSync.Apply(shared, label, new[] { 10.0, 12.0 });
            check(r.Added == 1 && r.AlreadyThere == 1, "станция занята чужим сечением — не дублируется");
            check(shared.Extra.Any(k => k.Value == "чужая метка" && Math.Abs(k.Key - 10.0) < 1e-9), "чужое сечение осталось");
            StationSync.Apply(shared, label, new double[0]);
            check(shared.Extra.Count(k => k.Value == "чужая метка") == 1 && shared.Stations.Contains(0.0), "очистка своего набора не задела чужое");

            // Две метки одной области независимы (разные правила).
            var two = new FakeRegion();
            StationSync.Apply(two, "A", new[] { 1.0, 2.0 });
            StationSync.Apply(two, "B", new[] { 3.0 });
            StationSync.Apply(two, "A", new[] { 1.0 });
            check(two.Extra.Count(k => k.Value == "B") == 1 && two.Extra.Count(k => k.Value == "A") == 1, "метки не мешают друг другу");

            // Отказ Civil на одной станции не обрывает остальные.
            var picky = new FakeRegion { Refuse = s => s > 100 };
            r = StationSync.Apply(picky, label, new[] { 5.0, 500.0, 10.0 });
            check(r.Failed == 1 && r.Added == 2 && r.LastError.Contains("500"), "отказ на одной станции: остальные записаны, ошибка названа");

            // Повторный вызов после отказа не зацикливается: набор не совпадает, но и не растёт.
            r = StationSync.Apply(picky, label, new[] { 5.0, 500.0, 10.0 });
            check(picky.Stations.Count == 2, "повтор после отказа не копит сечения");

            // Метки и группировка.
            check(StationSync.Label("доп", "BL") == "доп BL", "метка = описание + имя базовой линии");
            var groups = StationSync.GroupByLabel(
                new[] { "A", "B" },
                new[] { new StationRequest { Station = 1, Description = "A" }, new StationRequest { Station = 2, Description = "A" } },
                "BL");
            check(groups["A BL"].Count == 2 && groups["B BL"].Count == 0, "правило без сечений тоже получает метку (пустой набор снимет прежнее)");

            // Сквозная проверка на стене TW1: правила модели → станции → запись → повтор без изменений.
            SectionModel wall = TemplateLibrary.Tw1Wall("W", "W");
            var ramp = new PolylineProfile(0, 0, 20, 2);
            var ctx = new AlongContext { RegionStart = 0, RegionEnd = 20, OriginElevation = 0, BaselineProfile = ramp, TargetProfile = n => ramp };
            ctx.Scope.Set("BaseLayerStep", 0.15);
            ctx.Scope.Set("LayerStep", 0.45);
            ctx.Scope.Set("PipeStep", 5.0);

            var live = new FakeRegion();
            Func<SyncReport[]> pass = () =>
            {
                List<StationRequest> req = AlongRules.Compute(wall, ctx);
                Dictionary<string, List<double>> g = StationSync.GroupByLabel(wall.Rules.Select(x => x.Description), req, "BL");
                return g.Select(kv => StationSync.Apply(live, kv.Key, kv.Value)).ToArray();
            };

            SyncReport[] first = pass();
            int total = live.Stations.Count;
            check(total > 0 && first.Any(x => x.Added > 0), "первый проход записал сечения: " + total);
            SyncReport[] second = pass();
            check(second.All(x => x.Skipped) && live.Stations.Count == total, "второй проход ничего не меняет (нет эха)");

            // Профиль изменился (стал положе) — набор пересчитан, лишнее снято.
            ramp = new PolylineProfile(0, 0, 20, 1);
            ctx.TargetProfile = n => ramp;
            SyncReport[] third = pass();
            check(third.Any(x => x.Deleted > 0) && live.Stations.Count < total, "профиль изменился: лишние сечения сняты");
        }
    }
}
