using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MseSa.Model;

namespace MseSa.Generation
{
    /// <summary>
    /// Каталог инструментов (.atc) по образцу штатных пакетов Civil 3D: категория, по инструменту на
    /// модель, класс в DLL и параметры с названиями, значениями и перечислениями. Параметры описываются
    /// и здесь, и в коде подсборки: значения по умолчанию видны на палитре сразу, до первого Draw.
    /// </summary>
    internal static class AtcWriter
    {
        // Идентификатор типа инструмента «конструкция» — тот же во всех штатных и пользовательских пакетах.
        private const string StockToolRef = "{7F55AAC0-0256-48D7-BFA5-914702663FDE}";

        public static string Build(IList<SectionModel> models, string dllFile, string ns,
                                   IDictionary<string, string> icons, string categoryDisplay, string packageName)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\"?>");
            sb.AppendLine("<Category xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\">");
            sb.AppendLine("  <ItemID idValue=\"" + Id("category:" + packageName) + "\" />");
            sb.AppendLine("  <Properties>");
            sb.AppendLine("    <ItemName>" + X(categoryDisplay) + "</ItemName>");
            sb.AppendLine("    <Images>");
            sb.AppendLine("      <Image cx=\"93\" cy=\"123\" />");
            sb.AppendLine("    </Images>");
            sb.AppendLine("  </Properties>");
            sb.AppendLine("  <CustomData />");
            sb.AppendLine("  <Source />");
            sb.AppendLine("  <Palettes />");
            sb.AppendLine("  <Packages />");
            sb.AppendLine("  <Tools>");

            foreach (SectionModel m in models) AppendTool(sb, m, dllFile, ns, icons[m.Name], packageName);

            sb.AppendLine("  </Tools>");
            sb.AppendLine("  <StockTools />");
            sb.AppendLine("</Category>");
            return sb.ToString();
        }

        private static void AppendTool(StringBuilder sb, SectionModel m, string dllFile, string ns, string icon, string package)
        {
            sb.AppendLine("    <Tool>");
            sb.AppendLine("      <ItemID idValue=\"" + Id("tool:" + package + ":" + m.Name) + "\" />");
            sb.AppendLine("      <Properties>");
            sb.AppendLine("        <ItemName>" + X(string.IsNullOrEmpty(m.Display) ? m.Name : m.Display) + "</ItemName>");
            sb.AppendLine("        <Images>");
            sb.AppendLine("          <Image cx=\"64\" cy=\"64\" src=\".\\Images\\" + X(icon) + "\" />");
            sb.AppendLine("        </Images>");
            if (!string.IsNullOrEmpty(m.Description))
                sb.AppendLine("        <Description>" + X(m.Description) + "</Description>");
            sb.AppendLine("        <Keywords>" + X(m.Display + " " + m.Name + " subassembly MSE") + "</Keywords>");
            sb.AppendLine("        <Help>");
            sb.AppendLine("          <HelpFile />");
            sb.AppendLine("          <HelpCommand />");
            sb.AppendLine("          <HelpData />");
            sb.AppendLine("        </Help>");
            sb.AppendLine("      </Properties>");
            sb.AppendLine("      <Source />");
            sb.AppendLine("      <StockToolRef idValue=\"" + StockToolRef + "\" />");
            sb.AppendLine("      <Data>");
            sb.AppendLine("        <AeccDbSubassembly>");
            sb.AppendLine("          <GeometryGenerateMode>UseDotNet</GeometryGenerateMode>");
            sb.AppendLine("          <DotNetClass Assembly=\".\\" + X(dllFile) + "\">" + X(ns + "." + m.Name) + "</DotNetClass>");
            sb.AppendLine("          <Params>");

            foreach (ParamDef p in m.Params) AppendParam(sb, p);

            sb.AppendLine("          </Params>");
            sb.AppendLine("        </AeccDbSubassembly>");
            sb.AppendLine("        <Units>" + X(string.IsNullOrEmpty(m.Units) ? "m" : m.Units) + "</Units>");
            sb.AppendLine("      </Data>");
            sb.AppendLine("    </Tool>");
        }

        private static void AppendParam(StringBuilder sb, ParamDef p)
        {
            string type, value;
            List<EnumItem> items = null;

            switch (p.Kind)
            {
                case ParamKind.Double:
                    type = "Double"; value = Num(p.Default);
                    break;

                case ParamKind.String:
                    type = "String"; value = Convert.ToString(p.Default, CultureInfo.InvariantCulture);
                    break;

                case ParamKind.Bool:
                    // «Да/нет» в каталоге — Long со списком из двух значений: так же объявляет его код.
                    type = "Long"; value = (p.Default is bool && (bool)p.Default) ? "1" : "0";
                    items = new List<EnumItem>
                    {
                        new EnumItem { Key = "No", Display = "Нет", Value = 0 },
                        new EnumItem { Key = "Yes", Display = "Да", Value = 1 }
                    };
                    break;

                case ParamKind.Enum:
                    type = "Long"; value = Num(p.Default);
                    items = p.Items;
                    break;

                default:
                    type = "Long"; value = Num(p.Default);
                    break;
            }

            string description = string.IsNullOrEmpty(p.Description) ? " " : p.Description;
            sb.Append("            <" + p.Name + " DataType=\"" + type + "\" DisplayName=\"" + X(p.DisplayOrName) +
                      "\" Description=\"" + X(description) + "\">" + X(value));

            if (items != null && items.Count > 0)
            {
                sb.Append("<Enum>");
                foreach (EnumItem e in items)
                    sb.Append("<" + e.Key + " DisplayName=\"" + X(e.Display ?? e.Key) + "\">" +
                              e.Value.ToString(CultureInfo.InvariantCulture) + "</" + e.Key + ">");
                sb.Append("</Enum>");
            }

            sb.AppendLine("</" + p.Name + ">");
        }

        private static string Num(object v)
        {
            double d = v is double ? (double)v : 0.0;
            if (v is double == false)
                double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out d);
            return d.ToString("R", CultureInfo.InvariantCulture);
        }

        // Постоянный идентификатор от имени: повторная сборка даёт тот же ItemID, и Civil при импорте
        // заменяет инструмент, а не плодит копии.
        private static string Id(string seed)
        {
            using (var md5 = MD5.Create())
            {
                byte[] hash = md5.ComputeHash(Encoding.UTF8.GetBytes("MseSa|" + seed));
                return "{" + new Guid(hash).ToString().ToLowerInvariant() + "}";
            }
        }

        private static string X(string s)
        {
            return System.Security.SecurityElement.Escape(s ?? "");
        }
    }
}
