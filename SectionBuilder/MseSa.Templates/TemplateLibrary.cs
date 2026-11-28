using System;
using System.Collections.Generic;
using System.Linq;
using MseSa.Model;
using MseSa.Templates.BuiltIn;

namespace MseSa.Templates
{
    /// <summary>Встроенные заготовки и готовые сборки из них.</summary>
    public static class TemplateLibrary
    {
        /// <summary>Все встроенные заготовки: по вкладкам редактора.</summary>
        public static List<Template> All()
        {
            return new List<Template>
            {
                FrameAndFacing.WallFrame(),
                FrameAndFacing.FacingTw1(),
                ReinforcementAndFill.Geogrids(),
                ReinforcementAndFill.FillDrain(),
                BaseCourses.Foundation(),
                BaseCourses.CushionTw1(),
                BaseCourses.CushionStepped()
            };
        }

        public static Template Find(string id)
        {
            return All().FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.Ordinal));
        }

        public static List<Template> OfTab(TemplateTab tab)
        {
            return All().Where(t => t.Tab == tab).ToList();
        }

        /// <summary>
        /// Стена TW1 целиком: габариты, облицовка, георешётки, засыпка с дренажом, фундамент и подушка.
        /// Это то же сечение, что строит подсборка TW1_Typical.vb (без особых случаев верхних слоёв).
        /// Счётчики георешёток по умолчанию 0 — как в VB: задаются при установке конструкции.
        /// </summary>
        public static SectionModel Tw1Wall(string name, string display)
        {
            SectionModel m = ModelComposer.NewModel(name, display);
            m.Description = "Армогрунтовая стена с облицовкой TW1: слои георешёток, дренирующая засыпка, пристеночный дренаж, фундамент и щебёночная подушка.";

            ModelComposer.Add(m, FrameAndFacing.WallFrame());
            ModelComposer.Add(m, FrameAndFacing.FacingTw1());
            ModelComposer.Add(m, ReinforcementAndFill.Geogrids());
            ModelComposer.Add(m, ReinforcementAndFill.FillDrain());
            ModelComposer.Add(m, BaseCourses.Foundation());
            ModelComposer.Add(m, BaseCourses.CushionTw1());
            return m;
        }

        /// <summary>Только щебёночный матрас со ступенью у скачка (подсборка SubBaseElement).</summary>
        public static SectionModel SteppedCushion(string name, string display)
        {
            SectionModel m = ModelComposer.NewModel(name, display);
            m.Description = "Щебёночный матрас из слоёв геосетки; у границы области со скачком профиля углубляется на высоту ступени.";
            m.Params.Add(BuiltInParams.Side());
            ModelComposer.Add(m, BaseCourses.CushionStepped());
            return m;
        }
    }

    // Общий доступ к определению стороны: подсборке без «Габаритов» тоже нужен Side.
    internal static class BuiltInParams
    {
        public static ParamDef Side() { return B.Side(); }
    }
}
