using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using MseSa.Model;

namespace MseSa.Editor
{
    /// <summary>
    /// Значения, с которыми строится предпросмотр: параметры, цели (задана или нет и чему равна), контекст
    /// коридора (скачок профиля на границах области, расстояние до границ). Модель не меняют — только то, что
    /// показывает картинка, поэтому в историю отмены не попадают.
    /// </summary>
    internal sealed class PreviewInputs : ScrollViewer
    {
        private readonly EditorSession _session;
        private readonly Action _changed;

        public PreviewInputs(EditorSession session, Action changed)
        {
            _session = session;
            _changed = changed;
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            Rebuild();
        }

        public void Rebuild()
        {
            var f = new FormPanel { Margin = new Thickness(10) };

            f.Wide(Ui.Text(Loc.T("Параметры"), 12.5, true, Ui.Accent));
            foreach (ParamDef p in _session.Model.Params)
            {
                ParamDef param = p;
                if (p.Kind == ParamKind.Enum && p.Items.Count > 0)
                {
                    List<string> names = p.Items.Select(i => i.Display ?? i.Key).ToList();
                    EnumItem current = p.Items.FirstOrDefault(i => Math.Abs(i.Value - Number(_session.PreviewParams[p.Name])) < 1e-9);
                    f.Row(p.DisplayOrName, Ui.Combo(names, current == null ? null : (current.Display ?? current.Key), v =>
                    {
                        EnumItem item = param.Items.FirstOrDefault(i => (i.Display ?? i.Key) == v);
                        if (item == null) return;
                        _session.PreviewParams[param.Name] = (double)item.Value;
                        _session.SyncPreviewInputs();
                        _changed();
                    }));
                }
                else if (p.Kind == ParamKind.Bool)
                {
                    f.Row(p.DisplayOrName, Ui.Check("", _session.PreviewParams[p.Name] is bool && (bool)_session.PreviewParams[p.Name],
                        v => { _session.PreviewParams[param.Name] = v; _changed(); }));
                }
                else if (p.Kind == ParamKind.String)
                {
                    f.Row(p.DisplayOrName, Ui.Field(Convert.ToString(_session.PreviewParams[p.Name]), v => { _session.PreviewParams[param.Name] = v; _changed(); }));
                }
                else
                {
                    f.Row(p.DisplayOrName, Ui.Field(Show(Number(_session.PreviewParams[p.Name])), v =>
                    {
                        double d;
                        if (TryParse(v, out d)) { _session.PreviewParams[param.Name] = d; _changed(); }
                    }, v => { double d; return TryParse(v, out d) ? null : Loc.T("число"); }));
                }
            }

            if (_session.Model.Params.Count == 0) f.Wide(Ui.Text(Loc.T("Параметров нет."), 11.5, false, Ui.Muted));

            f.Wide(Spacer());
            f.Wide(Ui.Text(Loc.T("Цели"), 12.5, true, Ui.Accent));
            foreach (TargetDef t in _session.Model.Targets)
            {
                TargetDef target = t;
                double? now = _session.PreviewTargets.ContainsKey(t.Name) ? _session.PreviewTargets[t.Name] : null;

                var value = Ui.Field(now.HasValue ? Show(now.Value) : "0", v =>
                {
                    double d;
                    if (TryParse(v, out d) && _session.PreviewTargets[target.Name].HasValue)
                    { _session.PreviewTargets[target.Name] = d; _changed(); }
                }, v => { double d; return TryParse(v, out d) ? null : Loc.T("число"); });
                value.IsEnabled = now.HasValue;

                var on = Ui.Check(Loc.T("задана"), now.HasValue, v =>
                {
                    double d;
                    _session.PreviewTargets[target.Name] = v ? (TryParse(value.Text, out d) ? d : 0.0) : (double?)null;
                    value.IsEnabled = v;
                    _changed();
                });

                f.Row(t.DisplayOrName + " (" + (t.Kind == TargetKind.Elevation ? Loc.T("отметка") : t.Kind == TargetKind.Offset ? Loc.T("смещение") : Loc.T("поверхность")) + ")",
                      new StackPanel { Children = { on, value } },
                      Loc.T("Отметка — от точки присоединения, смещение — от неё наружу"));
            }

            if (_session.Model.Targets.Count == 0) f.Wide(Ui.Text(Loc.T("Целей нет."), 11.5, false, Ui.Muted));

            f.Wide(Spacer());
            f.Wide(Ui.Text(Loc.T("Положение в области коридора"), 12.5, true, Ui.Accent));
            f.Row("", Ui.Check(Loc.T("скачок профиля в начале области"), _session.PreviewStartStep, v => { _session.PreviewStartStep = v; _changed(); }));
            f.Row("", Ui.Check(Loc.T("скачок профиля в конце области"), _session.PreviewEndStep, v => { _session.PreviewEndStep = v; _changed(); }));
            f.Row(Loc.T("От начала, м"), Ui.Field(Show(_session.PreviewDistFromStart), v => { double d; if (TryParse(v, out d)) { _session.PreviewDistFromStart = d; _changed(); } }));
            f.Row(Loc.T("До конца, м"), Ui.Field(Show(_session.PreviewDistToEnd), v => { double d; if (TryParse(v, out d)) { _session.PreviewDistToEnd = d; _changed(); } }));
            f.Wide(Ui.Text(Loc.T("Нужны моделям, которые меняют сечение у границ области (подушка со ступенью, труба «пилой»)."), 11, false, Ui.Muted));

            Content = f;
        }

        private static UIElement Spacer() { return new Border { Height = 14 }; }

        private static double Number(object v)
        {
            if (v is double) return (double)v;
            if (v is bool) return (bool)v ? 1.0 : 0.0;
            double d;
            return double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0.0;
        }

        private static string Show(double d) { return d.ToString("R", CultureInfo.InvariantCulture); }

        private static bool TryParse(string v, out double d)
        {
            return double.TryParse((v ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out d);
        }
    }
}
