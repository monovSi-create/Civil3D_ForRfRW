using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.Runtime;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using static Autodesk.AutoCAD.LayerManager.LayerFilter;
using System.Collections.Specialized;
using System.Xml.Linq;
using Autodesk.Aec.ApplicationServices;
using Autodesk.AutoCAD.Geometry;
using System.Text.RegularExpressions;
using System.Diagnostics.Eventing.Reader;
using Surface = Autodesk.Civil.DatabaseServices.Surface;
using System.Web;
using System.Drawing;
using System.Security.Cryptography.X509Certificates;

// Классы с командами обязаны быть перечислены: при наличии любого CommandClass
// в сборке AutoCAD ищет команды только в перечисленных классах.
[assembly: CommandClass(typeof(Civil3D_commands.ExtractPolylines))]

namespace Civil3D_commands
{
    public class ExtractPolylines
    {
        [CommandMethod("MSE_WallPolylines")]
        public static void ExtractWallPolylines()
        {
            Document doc = Autodesk.AutoCAD.ApplicationServices.Application.DocumentManager.MdiActiveDocument;
            Database db = doc.Database;
            Editor ed = doc.Editor;

        }
        public static List<Polyline> RetrieveWallPolylines(Subassembly subassembly, Baseline baseline, BaselineRegion region)
        {
            return null;
        }
    }
}