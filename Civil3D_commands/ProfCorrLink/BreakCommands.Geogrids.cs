using System.Linq;
using Autodesk.AutoCAD.Runtime;
using Civil3D_commands.Shared;
using AcAp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace Civil3D_commands.AssociativeBreaks
{
    public partial class BreakCommands
    {
        // ------------------------------------------------------------------
        //  ГЕОРЕШЁТКИ В ВИДЕ ПРОФИЛЯ И В МОДЕЛИ
        //
        //  Рисуются сами при создании связи (MSE_LINKPROFILECORRIDOR) и после
        //  MSE_REBUILD. Команда нужна, когда их надо обновить вручную: поменяли
        //  стиль, слой или вид профиля, не трогая коридор.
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

            GeogridProfile.RebuildAll(doc, session, session.Links.ToList());
            ed.Regen();
        }
    }
}
