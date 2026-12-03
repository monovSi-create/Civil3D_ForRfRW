Imports System.Collections.Generic
Imports System.Globalization
Imports Autodesk.Civil.Runtime

''' <summary>
''' Язык элементов конструкции TW1 (TW1_Typical, TW1_Soil, TW1_Typical_DownToUp): русский в русской
''' Civil 3D, английский во всех остальных — по тем же правилам, что и интерфейс плагина (MseLoc).
'''
''' Исходные строки в коде — русские, они же ключи таблицы. Переводятся только видимые тексты:
''' подписи параметров, коды точек, связей и фигур, описания дополнительных пикетов, сообщения.
''' Ключи параметров (имена в Add/Value) НЕ переводятся: по ним сохранённые сборки находят свои
''' значения, а плагин — «Имя участка» и «Длина георешеток».
'''
''' Определение языка: переменная окружения MSE_LANG (ru / en), затем язык самой программы
''' (код языка в конце ключа реестра продукта — то же, что LOCALE), затем язык интерфейса Windows.
''' </summary>
Public NotInheritable Class SaLoc

    Private Shared _lang As Integer ' 0 — не определён, 1 — английский, 2 — русский

    Private Sub New()
    End Sub

    Public Shared ReadOnly Property IsRussian As Boolean
        Get
            If _lang = 0 Then _lang = If(Detect(), 2, 1)
            Return _lang = 2
        End Get
    End Property

    Private Shared Function Detect() As Boolean
        Dim env As String = Environment.GetEnvironmentVariable("MSE_LANG")
        If Not String.IsNullOrEmpty(env) Then
            Return env.StartsWith("ru", StringComparison.OrdinalIgnoreCase)
        End If
        Try
            ' Ключ реестра продукта оканчивается кодом языка программы:
            ' ...\ACAD-7106:419 — русская, ...:409 — английская.
            Dim key As String = ProductRootKey()
            Dim colon As Integer = If(key Is Nothing, -1, key.LastIndexOf(":"c))
            If colon >= 0 Then
                Dim lcid As Integer
                If Integer.TryParse(key.Substring(colon + 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, lcid) Then
                    Return (lcid And &H3FF) = &H19 ' LANG_RUSSIAN
                End If
            End If
        Catch
            ' вне программы (или до её загрузки) ключа может не быть
        End Try
        Return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName = "ru"
    End Function

    ' Отдельный метод: сборка AutoCAD нужна только при его вызове, а не при компиляции Detect
    ' (иначе вне программы падали бы и T, и Cur).
    <System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)>
    Private Shared Function ProductRootKey() As String
        Return Autodesk.AutoCAD.DatabaseServices.HostApplicationServices.Current.UserRegistryProductRootKey
    End Function

    ''' <summary>Текст на языке программы; строка без перевода остаётся русской.</summary>
    Public Shared Function T(ru As String) As String
        If String.IsNullOrEmpty(ru) OrElse IsRussian Then Return ru
        Dim en As String = Nothing
        If En_.TryGetValue(ru, en) Then Return en
        Return ru
    End Function

    ''' <summary>
    ''' Описание дополнительного пикета на языке программы. Пикеты, записанные при другом языке
    ''' («скачок облицовки X» ↔ «Facing step X»), так распознаются как свои и заменяются, а не копятся.
    ''' </summary>
    Public Shared Function Cur(description As String) As String
        If String.IsNullOrEmpty(description) Then Return description
        For Each ru As String In StationPrefixes
            Dim en As String = En_(ru)
            Dim other As String = If(IsRussian, en, ru)
            If description.StartsWith(other, StringComparison.Ordinal) Then
                Return T(ru) & description.Substring(other.Length)
            End If
        Next
        Return description
    End Function

    ''' <summary>
    ''' Подписи параметров на языке программы. Вызывается после объявления параметров:
    ''' ключ остаётся прежним, меняется только DisplayName.
    ''' </summary>
    Public Shared Sub NameParams(corridorState As CorridorState)
        If corridorState Is Nothing Then Return
        For Each p As ParamDouble In corridorState.ParamsDouble
            If En_.ContainsKey(p.Key) Then p.DisplayName = T(p.Key)
        Next
        For Each p As ParamLong In corridorState.ParamsLong
            If En_.ContainsKey(p.Key) Then p.DisplayName = T(p.Key)
        Next
        For Each p As ParamString In corridorState.ParamsString
            If En_.ContainsKey(p.Key) Then p.DisplayName = T(p.Key)
        Next
    End Sub

    ''' <summary>Начала описаний дополнительных пикетов (за ними идёт имя базовой линии).</summary>
    Private Shared ReadOnly StationPrefixes As String() = {
        "доп.сечения дренажной трубы ",
        "доп.сечения облицовочных блоков ",
        "скачок облицовки ",
        "скачок засыпки "
    }

    Private Shared ReadOnly En_ As New Dictionary(Of String, String) From {
        {"Проектный профиль", "Design profile"},
        {"Граница засыпки", "Backfill limit"},
        {"Профиль облицовочных блоков", "Facing block top profile"},
        {"Профиль тыльной стороны", "Back face profile"},
        {"Наклон лицевой грани", "Facing batter"},
        {"Горизонтальное смещение", "Horizontal setback"},
        {"Длина георешеток", "Geogrid length"},
        {"Шаг георешеток", "Geogrid vertical spacing"},
        {"Наклон дренажных призм", "Drainage prism slope"},
        {"Заложение дренажных призм", "Drainage prism slope ratio"},
        {"Ширина дренажных призм", "Drainage prism width"},
        {"Отступ первого слоя георешетки", "First geogrid layer height"},
        {"Перехлест геотекстиля", "Geotextile overlap"},
        {"Отступ первого слоя дренажа", "First drainage layer height"},
        {"Кол-во RE580", "Number of RE580 layers"},
        {"Кол-во RE570", "Number of RE570 layers"},
        {"Кол-во RE560", "Number of RE560 layers"},
        {"Кол-во RE540", "Number of RE540 layers"},
        {"Кол-во RE520", "Number of RE520 layers"},
        {"Разная глубина армирования", "Variable reinforcement length"},
        {"Зона 1: рядов георешеток", "Zone 1: geogrid layers (from bottom)"},
        {"Зона 1: длина георешеток", "Zone 1: geogrid length"},
        {"Зона 2: рядов георешеток", "Zone 2: geogrid layers"},
        {"Зона 2: длина георешеток", "Zone 2: geogrid length"},
        {"Зона 3: длина георешеток", "Zone 3 (all layers above): geogrid length"},
        {"Имя участка", "Region name"},
        {"Участок", "Region"},
        {"Толщина Подготовки", "Bedding course thickness"},
        {"Высота Фундамента", "Footing depth"},
        {"Ширина Фундамента", "Footing width"},
        {"Уклон дренажной трубы", "Drain pipe slope"},
        {"Шаг дренажных выпусков", "Drain outlet spacing"},
        {"Диаметр дренажной трубы", "Drain pipe diameter"},
        {"Геотекстиль", "Geotextile"},
        {"Геомембрана", "Geomembrane"},
        {"Дренирующий грунт", "Free-draining backfill"},
        {"Низ дренирующего грунта", "Free-draining backfill bottom"},
        {"Щебень дренажной призмы", "Drainage aggregate"},
        {"Щебень основания", "Crushed stone base"},
        {"Георешетка RE520", "Geogrid RE520"},
        {"Георешетка RE540", "Geogrid RE540"},
        {"Георешетка RE560", "Geogrid RE560"},
        {"Георешетка RE570", "Geogrid RE570"},
        {"Георешетка RE580", "Geogrid RE580"},
        {"Георешетка TX", "Geogrid TX"},
        {"_лицевая", "_face"},
        {"_тыльная", "_tail"},
        {"Коннектор", "Connector"},
        {"Дренажная труба", "Drain pipe"},
        {"Ось дренажной трубы", "Drain pipe centerline"},
        {"Низ дренажной трубы", "Drain pipe invert"},
        {"Лицевая грань блока", "Block face"},
        {"ось раскладки блоков", "Block layout line"},
        {"Ось первого ряда блоков", "First block course centerline"},
        {"Выравнивающий слой под МШБ", "Leveling pad under segmental blocks"},
        {"Низ выравнивающего слоя", "Leveling pad bottom"},
        {"Верх выравнивающего слоя", "Leveling pad top"},
        {"Цементная подготовка", "Cement leveling course"},
        {"Бетон фундамента", "Foundation concrete"},
        {"Гидроизоляция фундамента", "Foundation waterproofing"},
        {"Полиэтиленовая пленка", "Polyethylene sheeting"},
        {"Ось фундамента", "Foundation centerline"},
        {"Котлован", "Excavation"},
        {"Откосы", "Excavation side slopes"},
        {"доп.сечения дренажной трубы ", "Drain pipe extra stations "},
        {"доп.сечения облицовочных блоков ", "Facing block extra stations "},
        {"скачок облицовки ", "Facing step "},
        {"скачок засыпки ", "Backfill step "},
        {"Не приняты доп. сечения засыпки: ", "Backfill extra stations rejected by the corridor: "},
        {" из ", " of "},
        {"что-то неладное", "Unexpected wall geometry"},
        {"какая-то лажа с верхними слоями армогрунта", "Invalid geometry of the upper reinforced soil layers"}
    }

End Class
