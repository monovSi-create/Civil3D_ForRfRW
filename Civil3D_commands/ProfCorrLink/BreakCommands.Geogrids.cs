using System.Linq;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Civil3D_commands.Shared;
using AcAp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace Civil3D_commands.AssociativeBreaks
{
    public partial class BreakCommands
    {
        // ------------------------------------------------------------------
        //  ГЕОРЕШЁТКИ: ПОКАЗАТЬ / ОБНОВИТЬ / УДАЛИТЬ
        //
        //  Показать и Обновить строят одно и то же: полилинии в модели (как у
        //  MSE_ExtractCorridorPolylines, только лицевая линия решётки) и линии
        //  из двух точек в виде профиля. Удалить стирает и то и другое.
        //  Пока георешётки нарисованы, они сами следуют за коридором и видом профиля.
        // ------------------------------------------------------------------
        [CommandMethod("MSE_GEOGRIDS")]
        public void Geogrids()
        {
            var doc = AcAp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            var ed = doc.Editor;
            var session = BreakSession.Current;

            if (session == null || session.Links.Count == 0)
            {
                ed.WriteMessage(MseLoc.T("\nNo links in the drawing - start with MSE_LINKPROFILECORRIDOR."));
                return;
            }

            var pko = new PromptKeywordOptions(MseLoc.T("\nGeogrids"));
            pko.Keywords.Add("Show", MseLoc.T("Show"), MseLoc.T("Show"));
            pko.Keywords.Add("Update", MseLoc.T("Update"), MseLoc.T("Update"));
            pko.Keywords.Add("Delete", MseLoc.T("Delete"), MseLoc.T("Delete"));
            pko.Keywords.Default = "Show";
            pko.AllowNone = true;

            PromptResult pr = ed.GetKeywords(pko);
            if (pr.Status != PromptStatus.OK && pr.Status != PromptStatus.None) return;

            string action = pr.Status == PromptStatus.None ? "Show" : pr.StringResult;
            var links = session.Links.ToList();

            if (action == "Delete")
            {
                int erased = GeogridProfile.RemoveAll(doc, session, links);
                ed.WriteMessage(MseLoc.F("\nGeogrids deleted (model and profile view): {0} objects.", erased));
            }
            else
            {
                GeogridProfile.RebuildAll(doc, session, links);
            }

            ed.Regen();
        }
    }
}
