using System;
using System.Collections.Generic;
using System.Linq;
using MseSa.Engine;
using MseSa.Model;
using MseSa.Validation;

namespace MseSa.Editor
{
    /// <summary>Результат построения для предпросмотра: геометрия либо текст ошибки.</summary>
    public sealed class PreviewResult
    {
        public GeometryCollector Geometry;    // при ошибке — то, что успело построиться
        public string Error;

        /// <summary>Какой шаг построил точку или связь: для подсветки выбранного и щелчка по картинке.</summary>
        public readonly Dictionary<object, Step> Owners = new Dictionary<object, Step>();
    }

    /// <summary>
    /// Открытый в редакторе документ: модель, выбор, отмена правок, проверка и значения для предпросмотра.
    /// Все правки идут через <see cref="Edit"/>: он снимает снимок для отмены и оповещает окно, а окно
    /// перестраивает узлы, предпросмотр и проверку из модели (модель — источник истины, не картинка).
    /// </summary>
    public sealed class EditorSession
    {
        private const int UndoLimit = 80;

        private readonly List<string> _undo = new List<string>();
        private readonly List<string> _redo = new List<string>();

        public SectionModel Model { get; private set; }
        public string FilePath { get; set; }
        public bool Dirty { get; private set; }
        public List<Issue> Issues { get; private set; }

        public Step Selected { get; private set; }

        /// <summary>Модель изменилась (правка, отмена, загрузка).</summary>
        public event Action Changed;

        /// <summary>Выбор шага изменился.</summary>
        public event Action SelectionChanged;

        // ---------- значения для предпросмотра ----------
        public readonly Dictionary<string, object> PreviewParams = new Dictionary<string, object>();
        public readonly Dictionary<string, double?> PreviewTargets = new Dictionary<string, double?>();
        public double PreviewFlip = 1.0;
        public bool PreviewStartStep, PreviewEndStep;
        public double PreviewDistFromStart = 50.0, PreviewDistToEnd = 50.0;

        public EditorSession(SectionModel model)
        {
            Load(model, null);
        }

        public void Load(SectionModel model, string path)
        {
            Model = model;
            FilePath = path;
            Dirty = false;
            Selected = null;
            _undo.Clear();
            _redo.Clear();
            SyncPreviewInputs();
            Revalidate();
            if (Changed != null) Changed();
            if (SelectionChanged != null) SelectionChanged();
        }

        public void MarkSaved(string path)
        {
            FilePath = path;
            Dirty = false;
            if (Changed != null) Changed();
        }

        // ------------------------------------------------------------------
        //  ПРАВКИ И ОТМЕНА
        // ------------------------------------------------------------------

        /// <summary>Применить правку: снимок для отмены, сама правка, проверка, оповещение.</summary>
        public void Edit(Action change)
        {
            Snapshot(_undo);
            _redo.Clear();

            change();

            Dirty = true;
            if (Selected != null && !StepOps.All(Model.Steps).Contains(Selected)) Selected = null;
            SyncPreviewInputs();
            Revalidate();
            if (Changed != null) Changed();
        }

        /// <summary>
        /// Откатить правку, которая оборвалась исключением на полпути (склейка заготовки, например):
        /// модель возвращается к снимку, снятому в начале <see cref="Edit"/>, а в «повторить» ничего не попадает.
        /// </summary>
        public void Rollback()
        {
            if (_undo.Count == 0) return;

            string json = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);
            Model = ModelJson.FromJson(json);

            Selected = null;
            SyncPreviewInputs();
            Revalidate();
            if (Changed != null) Changed();
            if (SelectionChanged != null) SelectionChanged();
        }

        public bool CanUndo { get { return _undo.Count > 0; } }
        public bool CanRedo { get { return _redo.Count > 0; } }

        public void Undo() { Swap(_undo, _redo); }
        public void Redo() { Swap(_redo, _undo); }

        private void Swap(List<string> from, List<string> to)
        {
            if (from.Count == 0) return;

            List<int> path = PathOf(Selected);
            Snapshot(to);

            string json = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            Model = ModelJson.FromJson(json);

            Dirty = true;
            Selected = StepAt(path);
            SyncPreviewInputs();
            Revalidate();
            if (Changed != null) Changed();
            if (SelectionChanged != null) SelectionChanged();
        }

        private void Snapshot(List<string> stack)
        {
            stack.Add(ModelJson.ToJson(Model));
            if (stack.Count > UndoLimit) stack.RemoveAt(0);
        }

        // ------------------------------------------------------------------
        //  ВЫБОР
        // ------------------------------------------------------------------

        public void Select(Step step)
        {
            if (ReferenceEquals(step, Selected)) return;
            Selected = step;
            if (SelectionChanged != null) SelectionChanged();
        }

        /// <summary>Адрес шага индексами от корня: переживает перезагрузку модели при отмене.</summary>
        public List<int> PathOf(Step step)
        {
            if (step == null) return null;
            var path = new List<int>();
            return Locate(Model.Steps, step, path) ? path : null;
        }

        private static bool Locate(List<Step> list, Step target, List<int> path)
        {
            for (int i = 0; i < list.Count; i++)
            {
                path.Add(i);
                if (ReferenceEquals(list[i], target)) return true;

                int branch = 0;
                foreach (List<Step> child in StepOps.Children(list[i]))
                {
                    path.Add(branch++);
                    if (Locate(child, target, path)) return true;
                    path.RemoveAt(path.Count - 1);
                }

                path.RemoveAt(path.Count - 1);
            }

            return false;
        }

        public Step StepAt(List<int> path)
        {
            if (path == null || path.Count == 0) return null;

            List<Step> list = Model.Steps;
            Step step = null;
            int k = 0;
            while (k < path.Count)
            {
                if (path[k] < 0 || path[k] >= list.Count) return null;
                step = list[path[k++]];
                if (k >= path.Count) return step;

                List<List<Step>> kids = StepOps.Children(step).ToList();
                if (path[k] < 0 || path[k] >= kids.Count) return null;
                list = kids[path[k++]];
            }

            return step;
        }

        // ------------------------------------------------------------------
        //  ПРОВЕРКА И ПРЕДПРОСМОТР
        // ------------------------------------------------------------------

        private void Revalidate()
        {
            Issues = ModelValidator.Validate(Model);
        }

        /// <summary>Привести значения предпросмотра в соответствие модели: новые параметры — по умолчанию, лишние убрать.</summary>
        public void SyncPreviewInputs()
        {
            foreach (ParamDef p in Model.Params)
                if (!PreviewParams.ContainsKey(p.Name)) PreviewParams[p.Name] = p.Default;

            foreach (string stale in PreviewParams.Keys.Where(k => Model.FindParam(k) == null).ToList())
                PreviewParams.Remove(stale);

            foreach (TargetDef t in Model.Targets)
                if (!PreviewTargets.ContainsKey(t.Name)) PreviewTargets[t.Name] = null;

            foreach (string stale in PreviewTargets.Keys.Where(k => Model.FindTarget(k) == null).ToList())
                PreviewTargets.Remove(stale);

            // Сторона берётся из параметра Side, если он есть.
            object side;
            if (PreviewParams.TryGetValue("Side", out side) && side is double)
                PreviewFlip = Math.Abs((double)side - 1.0) < 1e-9 ? -1.0 : 1.0;
        }

        public PreviewResult RunPreview()
        {
            var result = new PreviewResult();
            try
            {
                var targets = new Dictionary<string, double>();
                foreach (KeyValuePair<string, double?> kv in PreviewTargets)
                    if (kv.Value.HasValue) targets[kv.Key] = kv.Value.Value;

                var context = new Dictionary<string, object>
                {
                    { "hasStartStep", PreviewStartStep }, { "hasEndStep", PreviewEndStep },
                    { "distFromStart", PreviewDistFromStart }, { "distToEnd", PreviewDistToEnd }
                };

                var sink = new GeometryCollector();
                var options = new RunOptions { Flip = PreviewFlip, Trace = (step, handle) => result.Owners[handle] = step };
                result.Geometry = sink;
                SectionEngine.Run(Model,
                    SectionEngine.CreateScope(Model, PreviewParams, targets, context, options), sink, options);
            }
            catch (Exception ex)
            {
                result.Error = ex.Message;
            }

            return result;
        }
    }
}
