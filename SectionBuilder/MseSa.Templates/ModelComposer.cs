using System;
using System.Collections.Generic;
using System.Linq;
using MseSa.Model;

namespace MseSa.Templates
{
    /// <summary>
    /// Склейка заготовок в модель сечения. Шаги заготовки копируются в модель одной группой,
    /// параметры и цели сливаются по имени, правила вдоль коридора дописываются.
    /// </summary>
    public static class ModelComposer
    {
        /// <summary>Пустая модель: имя — идентификатор (класс и сборка), название — для палитры.</summary>
        public static SectionModel NewModel(string name, string display)
        {
            return new SectionModel { Name = name, Display = display, Category = "MSE" };
        }

        /// <summary>
        /// Добавить заготовку в конец модели. Бросает <see cref="InvalidOperationException"/>, если
        /// заготовке нужна общая переменная, которой никто ещё не выдал, или если параметр/цель с тем
        /// же именем уже есть, но другого вида: молча склеить такие значило бы испортить сечение.
        /// </summary>
        public static void Add(SectionModel model, Template template)
        {
            if (model == null) throw new ArgumentNullException("model");
            if (template == null) throw new ArgumentNullException("template");

            // 1) Что заготовке нужно от предыдущих.
            HashSet<string> known = Declared(model);
            foreach (string need in template.Requires)
            {
                if (!known.Contains(need))
                    throw new InvalidOperationException(
                        "Заготовке «" + template.Display + "» нужна переменная «" + need +
                        "», которую никто не задаёт. Добавьте сначала заготовку, которая её выдаёт.");
            }

            // 2) Параметры и цели: общие по имени остаются одними, разные по виду — конфликт.
            foreach (ParamDef p in template.Body.Params)
            {
                ParamDef existing = model.FindParam(p.Name);
                if (existing == null) { model.Params.Add(ModelJson.CloneParam(p)); continue; }

                if (existing.Kind != p.Kind)
                    throw new InvalidOperationException(
                        "Параметр «" + p.Name + "» уже есть в модели как " + existing.Kind +
                        ", а заготовка «" + template.Display + "» объявляет его как " + p.Kind + ".");
            }

            foreach (TargetDef t in template.Body.Targets)
            {
                TargetDef existing = model.FindTarget(t.Name);
                if (existing == null) { model.Targets.Add(ModelJson.CloneTarget(t)); continue; }

                if (existing.Kind != t.Kind)
                    throw new InvalidOperationException(
                        "Цель «" + t.Name + "» уже есть в модели как " + existing.Kind +
                        ", а заготовка «" + template.Display + "» объявляет её как " + t.Kind + ".");
            }

            // 3) Общие переменные, которые заготовка выдаёт, объявляются в начале модели: группа
            //    шагов — своя область видимости, и присваивание из неё дойдёт до объявленной снаружи.
            int insertAt = 0;
            while (insertAt < model.Steps.Count && model.Steps[insertAt] is LetStep && IsProvided(model.Steps[insertAt], model))
                insertAt++;

            foreach (string name in template.Provides)
            {
                if (model.Steps.OfType<LetStep>().Any(l => l.Name == name)) continue;
                model.Steps.Insert(insertAt++, new LetStep { Name = name, Value = "0", Comment = "выдаёт «" + template.Display + "»" });
            }

            // 4) Сами шаги — группой, и правила.
            var group = new GroupStep { Name = template.Display, Comment = template.Description };
            group.Body.AddRange(ModelJson.CloneSteps(template.Body.Steps));
            model.Steps.Add(group);

            foreach (AlongRule r in template.Body.Rules) model.Rules.Add(ModelJson.CloneRule(r));
        }

        // Объявленные в корне переменные: параметры, цели и общие let на верхнем уровне.
        private static HashSet<string> Declared(SectionModel model)
        {
            var s = new HashSet<string>(StringComparer.Ordinal);
            foreach (ParamDef p in model.Params) s.Add(p.Name);
            foreach (TargetDef t in model.Targets) { s.Add(t.Name); s.Add("has." + t.Name); }
            foreach (LetStep l in model.Steps.OfType<LetStep>()) s.Add(l.Name);
            return s;
        }

        // Вставляемые заготовкой let идут ПОДРЯД в начале — отличаем их по пометке в комментарии.
        private static bool IsProvided(Step s, SectionModel model)
        {
            return s.Comment != null && s.Comment.StartsWith("выдаёт «", StringComparison.Ordinal);
        }
    }
}
