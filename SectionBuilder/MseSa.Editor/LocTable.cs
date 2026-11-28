using System.Collections.Generic;

namespace MseSa.Editor
{
    /// <summary>
    /// Английские тексты интерфейса. Ключ — русская строка как в исходнике. Составные строки переведены кусками,
    /// поэтому порядок слов в английском совпадает с русским («steps: 12»).
    /// </summary>
    internal static class LocTable
    {
        public static Dictionary<string, string> English()
        {
            var d = new Dictionary<string, string>();

            // ---- заготовки (названия и описания из MseSa.Templates) ----
            d["Габариты стены"] = "Wall envelope";
            d["Сторона установки, высота стены (по верхнему профилю или параметром) и наклон лицевой грани."] = "Installation side, wall height (from the top profile or by parameter) and facing slope.";
            d["Облицовка TW1 (блоки)"] = "TW1 facing (blocks)";
            d["Облицовочные блоки TW1: ряды со сдвигом, нижний блок, выравнивающий слой сверху."] = "TW1 facing blocks: offset rows, bottom block, levelling course on top.";
            d["Георешётки по слоям"] = "Geogrids by layer";
            d["Слои георешёток RE580…RE520 по числу слоёв каждого типа; шаг, длина и отступ первого слоя — параметры."] = "RE580…RE520 geogrid layers by layer count of each type; spacing, length and first layer offset are parameters.";
            d["Засыпка и пристеночный дренаж"] = "Backfill and wall drainage";
            d["Дренирующий грунт слоями, щебёночные призмы дренажа с геотекстилем, дренажная труба и геомембрана."] = "Free-draining soil in layers, crushed-stone drainage prisms with geotextile, drain pipe and geomembrane.";
            d["Фундамент и подготовка"] = "Foundation and bedding";
            d["Бетонный фундамент под облицовкой, цементная подготовка под блоками, гидроизоляция, плёнка."] = "Concrete foundation under the facing, cement bedding under the blocks, waterproofing, film.";
            d["Щебёночная подушка (котлован со ступенями)"] = "Crushed-stone cushion (stepped excavation)";
            d["Щебёночное основание в котловане, геотекстиль и три слоя геосетки TX под стеной TW1."] = "Crushed-stone base in the excavation, geotextile and three TX geogrid layers under the TW1 wall.";
            d["Щебёночный матрас со ступенью у скачка"] = "Crushed-stone mattress with a step at the profile jump";
            d["Матрас из слоёв геосетки; у границы области со скачком профиля углубляется на высоту ступени."] = "Mattress of geogrid layers; deepens by the step height at a region boundary with a profile jump.";

            // ---- окно ----
            d["Редактор сечений MSE"] = "MSE Section Editor";
            d["Редактор сечений MSE — "] = "MSE Section Editor — ";
            d["Новая ▾"] = "New ▾";
            d["Открыть…"] = "Open…";
            d["Сохранить"] = "Save";
            d["Сохранить как…"] = "Save as…";
            d["Отменить"] = "Undo";
            d["Повторить"] = "Redo";
            d["Создать пакет для Civil 3D…"] = "Create Civil 3D package…";
            d["Стена: габариты (пустая основа)"] = "Wall: envelope (empty base)";
            d["Стена TW1 целиком"] = "Complete TW1 wall";
            d["Щебёночный матрас со ступенью"] = "Crushed-stone mattress with a step";
            d["Совсем пустая"] = "Completely empty";
            d["АГС TW1: стена с дренажом"] = "TW1 MSE wall with drainage";
            d["Стена"] = "Wall";
            d["Сечение"] = "Section";
            d["Сторона"] = "Side";
            d["Справа"] = "Right";
            d["Слева"] = "Left";

            d["Шаги"] = "Steps";
            d["Значения"] = "Values";
            d["Параметры"] = "Parameters";
            d["Цели"] = "Targets";
            d["Правила"] = "Rules";
            d["Проверка"] = "Check";
            d["Проверка ✓"] = "Check ✓";
            d["Проверка ("] = "Check (";
            d["Модель"] = "Model";
            d["Вписать"] = "Fit";
            d["Двойной щелчок по картинке — то же"] = "Double-click the picture does the same";
            d["Расположить заново"] = "Re-arrange";
            d["Вернуть автоматическую раскладку узлов"] = "Restore the automatic node layout";
            d["Узлы: порядок выполнения слева направо, провода — переменные и точки между шагами"] = "Nodes: execution order left to right; wires are variables and points passed between steps";

            d["Модель сечения (*.json)|*.json"] = "Section model (*.json)|*.json";
            d["Открыть модель"] = "Open model";
            d["Сохранить модель"] = "Save model";
            d["Файл не прочитан"] = "File could not be read";
            d["Не сохранено"] = "Not saved";
            d["Сохранить изменения в модели «"] = "Save changes to the model “";
            d["Несохранённые изменения"] = "Unsaved changes";
            d["В модели есть ошибки — пакет не соберётся. Они перечислены на вкладке «Проверка»."] = "The model has errors, so the package cannot be built. They are listed on the “Check” tab.";
            d["Замечаний нет: модель можно собрать в пакет."] = "No issues: the model can be built into a package.";

            d["не сохранено"] = "not saved";
            d["   |   шагов: "] = "   |   steps: ";
            d["   |   параметров: "] = "   |   parameters: ";
            d["   |   целей: "] = "   |   targets: ";
            d["   |   ошибок: "] = "   |   errors: ";
            d[", предупреждений: "] = ", warnings: ";
            d["   |   точек: "] = "   |   points: ";
            d[", фигур: "] = ", shapes: ";
            d["   |   ОШИБКА ПОСТРОЕНИЯ"] = "   |   BUILD ERROR";
            d["Ошибка построения:"] = "Build error:";
            d["Нечего показывать: модель не создаёт геометрию"] = "Nothing to show: the model creates no geometry";
            d["ось"] = "axis";

            // ---- вкладка «Модель» и общие подписи ----
            d["Имя"] = "Name";
            d["Название"] = "Title";
            d["Каталог"] = "Catalog";
            d["Единицы"] = "Units";
            d["Описание"] = "Description";
            d["Имя класса подсборки и файла пакета"] = "Subassembly class and package file name";
            d["Как инструмент назван на палитре"] = "How the tool is named on the palette";
            d["Вкладка каталога инструментов Civil 3D"] = "Civil 3D tool catalog tab";
            d["латиница, цифры и _, не с цифры"] = "Latin letters, digits and _, not starting with a digit";
            d["число"] = "number";
            d["число или пусто"] = "number or empty";
            d["целое число больше нуля"] = "an integer greater than zero";
            d["обязательно"] = "required";
            d["от 0 до 0.1"] = "from 0 to 0.1";

            // ---- шаблоны (палитра слева) ----
            d["Общее"] = "General";
            d["Облицовочные элементы"] = "Facing elements";
            d["Армирующие элементы"] = "Reinforcing elements";
            d["Слои засыпки"] = "Fill layers";
            d["Основание"] = "Base";
            d["Мои"] = "Mine";
            d["Добавить в модель"] = "Add to model";
            d["Склеить выбранную заготовку с моделью: шаги группой, параметры и цели по имени"] = "Merge the selected template into the model: steps as a group, parameters and targets by name";
            d["Из файла…"] = "From file…";
            d["Заготовка из JSON-файла"] = "Template from a JSON file";
            d["Заготовка из файла"] = "Template from file";
            d["Шаблон (*.json)|*.json"] = "Template (*.json)|*.json";
            d["Выберите заготовку."] = "Select a template.";
            d["\nНужно от предыдущих: "] = "\nRequires from previous: ";
            d["\nВыдаёт: "] = "\nProvides: ";
            d["Заготовка не добавлена"] = "Template not added";

            // ---- дерево шагов и поля шага ----
            d["Переменная"] = "Variable";
            d["Точка"] = "Point";
            d["Связь"] = "Link";
            d["Контур"] = "Path";
            d["Цикл"] = "Loop";
            d["Условие"] = "Condition";
            d["Группа"] = "Group";
            d["+ после"] = "+ after";
            d["+ внутрь"] = "+ inside";
            d["Добавить после выбранного шага"] = "Add after the selected step";
            d["Добавить внутрь выбранной группы, цикла или условия"] = "Add inside the selected group, loop or condition";
            d["Выше (раньше выполняется)"] = "Up (runs earlier)";
            d["Ниже (позже выполняется)"] = "Down (runs later)";
            d["Копия"] = "Copy";
            d["Удалить"] = "Delete";
            d["В шаблон…"] = "To template…";
            d["Сохранить выбранную группу как свой шаблон"] = "Save the selected group as your own template";
            d["то"] = "then";
            d["иначе"] = "else";
            d["(выключен)"] = "(disabled)";
            d["Удаление шага"] = "Delete step";
            d["Удалить «"] = "Delete “";
            d["» со всем содержимым?"] = "” with all its contents?";
            d["Шаблон"] = "Template";
            d["Выберите группу верхнего уровня: в шаблон сохраняются целые группы."] = "Select a top-level group: whole groups are saved as templates.";
            d["Шаблон не сохранён"] = "Template not saved";
            d["Сохранить как шаблон"] = "Save as template";
            d["Название шаблона"] = "Template name";
            d["Вкладка, в которой будет предложен шаблон (также виден на «Мои»)"] = "Tab where the template will be offered (also visible on “Mine”)";
            d["Отмена"] = "Cancel";

            d["Выберите узел на схеме или шаг в дереве."] = "Select a node on the diagram or a step in the tree.";
            d["Включён в построение"] = "Included in the build";
            d["Значение"] = "Value";
            d["Смещение"] = "Offset";
            d["Отметка"] = "Elevation";
            d["Коды"] = "Codes";
            d["От точки"] = "From point";
            d["До точки"] = "To point";
            d["Точки"] = "Points";
            d["Рёбра"] = "Edges";
            d["Замкнутый контур"] = "Closed path";
            d["Коды связей"] = "Link codes";
            d["Коды фигуры"] = "Shape codes";
            d["Счётчик"] = "Counter";
            d["От"] = "From";
            d["Шаг"] = "Step";
            d["Повторов"] = "Repeats";
            d["Пока (условие)"] = "While (condition)";
            d["Предел"] = "Limit";
            d["Комментарий"] = "Comment";
            d["Читает: "] = "Reads: ";
            d["Задаёт: "] = "Sets: ";
            d["Выражение. Уже объявленная выше переменная обновляется (так копятся суммы в циклах)."] = "Expression. A variable already declared above is updated (this is how sums accumulate in loops).";
            d["Поля точки в выражениях: имя.o (смещение) и имя.e (отметка)"] = "Point fields in expressions: name.o (offset) and name.e (elevation)";
            d["Растёт от оси наружу; сторона учитывается при построении"] = "Grows from the axis outwards; the side is applied when building";
            d["От точки присоединения"] = "From the attachment point";
            d["Коды точки через запятую"] = "Point codes, comma-separated";
            d["Имена ранее созданных точек через запятую, по порядку обхода"] = "Names of previously created points, comma-separated, in traversal order";
            d["Общие для всех рёбер"] = "Common to all edges";
            d["Свои коды ребра: «номер: код1 | код2; номер: код». Заменяют общие."] = "Per-edge codes: “index: code1 | code2; index: code”. They replace the common ones.";
            d["Замкнутый контур с кодами фигуры даёт материал (shape)"] = "A closed path with shape codes produces a material (shape)";
            d["Число повторений. Пусто условие — считается по нему"] = "Number of repetitions. If a condition is set, it is used instead";
            d["Если задано, цикл идёт, пока условие истинно"] = "If set, the loop runs while the condition is true";
            d["Предохранитель от бесконечного цикла"] = "Safeguard against an endless loop";
            d[" нет (в контуре их "] = " does not exist (the path has ";
            d["ребра "] = "edge ";
            d["формат: номер: код | код; номер: код"] = "format: index: code | code; index: code";
            d[" точек"] = " points";
            d[" шагов"] = " steps";
            d[", фигура «"] = ", shape “";
            d["для "] = "for ";
            d["если"] = "if";
            d["пока "] = "while ";
            d["замкнутый контур"] = "closed path";
            d["цепочка"] = "chain";

            // ---- значения предпросмотра ----
            d["Параметров нет."] = "No parameters.";
            d["Целей нет."] = "No targets.";
            d["задана"] = "set";
            d["отметка"] = "elevation";
            d["смещение"] = "offset";
            d["поверхность"] = "surface";
            d["Отметка — от точки присоединения, смещение — от неё наружу"] = "Elevation is from the attachment point, offset is outwards from it";
            d["Положение в области коридора"] = "Position within the corridor region";
            d["скачок профиля в начале области"] = "profile jump at the region start";
            d["скачок профиля в конце области"] = "profile jump at the region end";
            d["От начала, м"] = "From start, m";
            d["До конца, м"] = "To end, m";
            d["Нужны моделям, которые меняют сечение у границ области (подушка со ступенью, труба «пилой»)."] = "Needed by models that change the section at region boundaries (stepped cushion, sawtooth pipe).";

            // ---- параметры, цели, правила ----
            d["Нечего показывать"] = "Nothing to show";
            d["Удалить выбранное"] = "Delete the selected item";
            d["Добавить"] = "Add";
            d["Добавить: "] = "Add: ";
            d["Параметр"] = "Parameter";
            d["Цель"] = "Target";
            d["Вид"] = "Kind";
            d["По умолчанию"] = "Default";
            d["Минимум"] = "Minimum";
            d["Максимум"] = "Maximum";
            d["Элементы"] = "Items";
            d["Раздел"] = "Group";
            d["Идентификатор: он же имя в выражениях и в .atc"] = "Identifier: also the name in expressions and in the .atc";
            d["Что видит пользователь в Civil 3D"] = "What the user sees in Civil 3D";
            d["По строке: ключ | название | значение"] = "One per line: key | title | value";
            d["В выражениях: Имя (значение, NaN если не задана) и has.Имя"] = "In expressions: Name (value, NaN if unset) and has.Name";
            d["Так цель называется в окне целей коридора"] = "How the target is named in the corridor targets window";
            d["Elevation — отметка (профиль), Offset — смещение, Surface — поверхность"] = "Elevation — elevation (profile), Offset — offset, Surface — surface";
            d["уровни"] = "levels";
            d["шаг"] = "step";
            d["изломы"] = "breaks";
            d["переход"] = "transition";
            d["скачок слоёв"] = "layer jump";
            d["доп.сечения по шагу"] = "extra sections by step";
            d["изломы профиля"] = "profile breaks";
            d["переход у скачка"] = "transition at the jump";
            d["Уровни слоёв: "] = "Layer levels: ";
            d["По шагу: "] = "By step: ";
            d["Изломы: "] = "Breaks: ";
            d["Переход у скачка: "] = "Transition at the jump: ";
            d["Метка"] = "Label";
            d["Полузазор"] = "Half gap";
            d["Цель-профиль"] = "Profile target";
            d["Нижний уровень"] = "Lowest level";
            d["Шаг уровней"] = "Level step";
            d["Число уровней"] = "Level count";
            d["Шаг вдоль оси"] = "Step along axis";
            d["Отступ от начала"] = "Offset from start";
            d["Отступ"] = "Offset";
            d["Высота"] = "Height";
            d["Заложение"] = "Slope";
            d["Зонд"] = "Probe";
            d["По метке (плюс имя базовой линии) свои сечения отличают от чужих"] = "The label (plus the baseline name) tells our own sections from foreign ones";
            d["Пары сечений «до» и «после» излома"] = "Pairs of sections just before and after a break";
            d["На сколько отступить от границы, чтобы увидеть скачок профиля"] = "How far to step off the boundary to see the profile jump";

            // ---- узлы и провода ----
            d["Входы"] = "Inputs";
            d["Выход"] = "Output";
            d["{0} шт."] = "{0} pcs.";
            d["включено узлов: {0} из {1}"] = "nodes included: {0} of {1}";
            d["выключен — не входит в построение"] = "disabled — not part of the build";
            d["Зависимость: "] = "Dependency: ";
            d["Провод включения: щёлкните и нажмите Delete (или дважды щёлкните), чтобы выключить узел"] = "Include wire: click and press Delete (or double-click) to disable the node";
            d["Сюда тянут провод от узла, чтобы включить его в построение"] = "Drag a wire from a node here to include it in the build";
            d["Протяните провод от этого кружка к узлу «Сечение», чтобы включить узел в построение"] = "Drag a wire from this circle to the “Section” node to include the node in the build";
            d["Отсоединить (выключить узел)"] = "Disconnect (disable the node)";
            d["Включить в построение"] = "Include in the build";
            d["Выключить (отсоединить от сечения)"] = "Disable (disconnect from the section)";
            d["Удалить узел"] = "Delete node";
            d["Удалить узел и ненужные параметры и цели"] = "Delete node and unneeded parameters and targets";
            d["Вместе с узлом уйдут параметры и цели, на которые больше никто не ссылается"] = "Parameters and targets that nothing else refers to will be deleted along with the node";
            d["Вместе с узлом «{0}» будут удалены параметры и цели, на которые больше никто не ссылается:\n\n{1}"] = "Together with the node “{0}” the parameters and targets that nothing else refers to will be deleted:\n\n{1}";
            d["Удаление узла"] = "Delete node";

            // ---- создание пакета ----
            d["Создать пакет конструкции для Civil 3D"] = "Create a construction package for Civil 3D";
            d["Модель: "] = "Model: ";
            d["Создать пакет"] = "Create package";
            d["Закрыть"] = "Close";
            d["Имя пакета"] = "Package name";
            d["Каталог в палитре"] = "Palette catalog";
            d["Папка"] = "Folder";
            d["Значок (PNG)"] = "Icon (PNG)";
            d["Файл .pkt и имя сборки: латиница, цифры, _"] = "The .pkt file and assembly name: Latin letters, digits, _";
            d["Название вкладки каталога инструментов Civil 3D"] = "Name of the Civil 3D tool catalog tab";
            d["PNG, лучше квадратный; приводится к 64×64. Пусто — значок рисуется по умолчанию."] = "PNG, preferably square; resized to 64×64. Empty — a default icon is drawn.";
            d["Идёт сборка: компиляция подсборки через Roslyn занимает несколько секунд…"] = "Building: compiling the subassembly with Roslyn takes a few seconds…";
            d["\n\nГотово. Импортируйте пакет в Civil 3D: палитра инструментов → правая кнопка → «Импорт…» → "] = "\n\nDone. Import the package in Civil 3D: tool palette → right-click → “Import…” → ";
            d["\n\nПакет не создан."] = "\n\nThe package was not created.";
            d["Не найдена папка Autodesk с библиотеками Civil 3D — генерация невозможна."] = "The Autodesk folder with the Civil 3D libraries was not found — generation is impossible.";
            d["Не найден генератор: "] = "Generator not found: ";
            d["Генератор не ответил за 5 минут."] = "The generator did not respond within 5 minutes.";
            d["Генератор не запустился: "] = "The generator failed to start: ";
            d["Папка Autodesk с библиотеками Civil 3D не найдена — собрать пакет не получится."] = "The Autodesk folder with the Civil 3D libraries was not found — the package cannot be built.";

            // ---- конструктор своего шаблона ----
            d["Вкладка, в которой будет предложен шаблон"] = "Tab where the template will be offered";
            d["Добавить…"] = "Add…";
            d["Добавьте хотя бы одну точку."] = "Add at least one point.";
            d["Заполнить таблицы прямоугольным блоком"] = "Fill the tables with a rectangular block";
            d["Мой элемент"] = "My element";
            d["Новый шаблон"] = "New template";
            d["Пример"] = "Example";
            d["Результат"] = "Result";
            d["Связи"] = "Links";
            d["Фигуры"] = "Shapes";
            d["Смещение растёт от оси наружу, отметка — вверх, обе от точки присоединения; это выражения, в них можно использовать параметры и цели модели. Коды перечисляются через запятую. Последняя пустая строка таблицы — для новой записи."] =
                "Offset grows outwards from the axis, elevation upwards, both from the attachment point; they are expressions and may use the model's parameters and targets. Codes are comma-separated. The last empty table row is for a new entry.";
            d["Создать свой шаблон из точек, связей и фигур, как в Subassembly Composer."] = "Create your own template from points, links and shapes, as in Subassembly Composer.";
            d["Создать шаблон"] = "Create template";
            d["Создать шаблон…"] = "Create template…";
            d["Сразу добавить в модель"] = "Add to the model right away";
            d["Точек: {0}, связей: {1}, фигур: {2}"] = "Points: {0}, links: {1}, shapes: {2}";
            d["Удалить шаблон «{0}»?"] = "Delete the template “{0}”?";
            d["Удалить шаблон"] = "Delete template";
            d["Шаблон не удалён"] = "Template not deleted";
            d["Из точки"] = "From point";
            d["В точку"] = "To point";
            d["Точки по кругу (через запятую)"] = "Points in order (comma-separated)";
            d["Коды границы"] = "Boundary codes";

            return d;
        }
    }
}
