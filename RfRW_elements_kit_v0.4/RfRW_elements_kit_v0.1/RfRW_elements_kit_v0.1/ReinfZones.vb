Imports Autodesk.Civil.Runtime

''' <summary>
''' Разная глубина армирования: до трёх зон по высоте стены со своей длиной георешёток.
''' Ряды считаются снизу (первый ряд — нижняя георешётка):
'''   зона 1 — первые «Зона 1: рядов» рядов, длина «Зона 1: длина георешеток»;
'''   зона 2 — следующие «Зона 2: рядов» рядов, длина «Зона 2: длина георешеток»;
'''   зона 3 — все ряды выше, длина «Зона 3: длина георешеток».
''' Зона с нулём рядов пропускается, так что зон может быть и две, и одна.
''' Пока переключатель «Разная глубина армирования» выключен, все ряды берут «Длина георешеток».
''' Общий для TW1, MB1 и геопанели: каждый элемент объявляет параметры (AddInputParams),
''' читает их в Draw (Read) и спрашивает длину ряда (LengthAt).
''' </summary>
Public NotInheritable Class ReinfZones

    Public Const PEnabled As String = "Разная глубина армирования"
    Public Const PRows1 As String = "Зона 1: рядов георешеток"
    Public Const PLen1 As String = "Зона 1: длина георешеток"
    Public Const PRows2 As String = "Зона 2: рядов георешеток"
    Public Const PLen2 As String = "Зона 2: длина георешеток"
    Public Const PLen3 As String = "Зона 3: длина георешеток"

    Private Const Rows1Default As Integer = 3
    Private Const Rows2Default As Integer = 6

    Public ReadOnly Enabled As Boolean
    Public ReadOnly Rows1 As Integer
    Public ReadOnly Rows2 As Integer
    Public ReadOnly Len1 As Double
    Public ReadOnly Len2 As Double
    Public ReadOnly Len3 As Double

    ''' <summary>Выключено: все ряды одной длины.</summary>
    Public Shared ReadOnly Off As New ReinfZones(False, 0, 0, 0, 0, 0)

    Private Sub New(enabled As Boolean, rows1 As Integer, rows2 As Integer, len1 As Double, len2 As Double, len3 As Double)
        Me.Enabled = enabled
        Me.Rows1 = rows1
        Me.Rows2 = rows2
        Me.Len1 = len1
        Me.Len2 = len2
        Me.Len3 = len3
    End Sub

    ''' <summary>Объявить параметры зон (в GetInputParametersImplement). Длины по умолчанию — общая длина.</summary>
    Public Shared Sub AddInputParams(corridorState As CorridorState, defaultLength As Double)
        Dim b As ParamBool = corridorState.ParamsBool.Add(PEnabled, False)
        b.DisplayName = SaLoc.T(PEnabled)
        Dim l As ParamLong = corridorState.ParamsLong.Add(PRows1, Rows1Default)
        l.DisplayName = SaLoc.T(PRows1)
        Dim d As ParamDouble = corridorState.ParamsDouble.Add(PLen1, defaultLength)
        d.DisplayName = SaLoc.T(PLen1)
        l = corridorState.ParamsLong.Add(PRows2, Rows2Default)
        l.DisplayName = SaLoc.T(PRows2)
        d = corridorState.ParamsDouble.Add(PLen2, defaultLength)
        d.DisplayName = SaLoc.T(PLen2)
        d = corridorState.ParamsDouble.Add(PLen3, defaultLength)
        d.DisplayName = SaLoc.T(PLen3)
    End Sub

    ''' <summary>
    ''' Объявить параметры зон в конце DrawImplement, рядом с остальными «param = params*.Add(...)».
    ''' Civil 3D берёт список параметров подсборки из Draw, а не из GetInputParameters (проверено
    ''' 5 декабря 2026: при вставке с палитры GetInputParameters не вызывался ни разу), поэтому без
    ''' этого вызова параметров зон в свойствах нет. Значения - текущие, нет - по умолчанию.
    ''' </summary>
    Public Shared Sub AddDrawParams(corridorState As CorridorState, defaultLength As Double)
        Dim enabled As Boolean = False
        Try
            enabled = corridorState.ParamsBool.Value(PEnabled)
        Catch
        End Try
        Dim b As ParamBool = corridorState.ParamsBool.Add(PEnabled, enabled)
        b.DisplayName = SaLoc.T(PEnabled)
        Dim l As ParamLong = corridorState.ParamsLong.Add(PRows1, ReadLong(corridorState, PRows1, Rows1Default))
        l.DisplayName = SaLoc.T(PRows1)
        Dim d As ParamDouble = corridorState.ParamsDouble.Add(PLen1, ReadDouble(corridorState, PLen1, defaultLength))
        d.DisplayName = SaLoc.T(PLen1)
        l = corridorState.ParamsLong.Add(PRows2, ReadLong(corridorState, PRows2, Rows2Default))
        l.DisplayName = SaLoc.T(PRows2)
        d = corridorState.ParamsDouble.Add(PLen2, ReadDouble(corridorState, PLen2, defaultLength))
        d.DisplayName = SaLoc.T(PLen2)
        d = corridorState.ParamsDouble.Add(PLen3, ReadDouble(corridorState, PLen3, defaultLength))
        d.DisplayName = SaLoc.T(PLen3)
    End Sub

    Private Shared Function ReadDouble(cs As CorridorState, key As String, fallback As Double) As Double
        Try
            Return cs.ParamsDouble.Value(key)
        Catch
            Return fallback
        End Try
    End Function

    ''' <summary>
    ''' Прочитать зоны (в Draw, после проверки общей длины). Длина зоны меньше minLength — ошибка
    ''' коридора и общая длина вместо неё; в чертежах до этой функции параметров нет — тогда выключено.
    ''' </summary>
    Public Shared Function Read(corridorState As CorridorState, baseLength As Double, minLength As Double) As ReinfZones
        Dim enabled As Boolean = False
        Try
            enabled = corridorState.ParamsBool.Value(PEnabled)
        Catch
        End Try
        If Not enabled Then Return Off

        Dim rows1 As Integer = Math.Max(0, CInt(ReadLong(corridorState, PRows1, Rows1Default)))
        Dim rows2 As Integer = Math.Max(0, CInt(ReadLong(corridorState, PRows2, Rows2Default)))
        Dim len1 As Double = ReadLength(corridorState, PLen1, baseLength, minLength)
        Dim len2 As Double = ReadLength(corridorState, PLen2, baseLength, minLength)
        Dim len3 As Double = ReadLength(corridorState, PLen3, baseLength, minLength)
        Return New ReinfZones(True, rows1, rows2, len1, len2, len3)
    End Function

    ''' <summary>Длина георешётки ряда row (1 — нижний ряд).</summary>
    Public Function LengthAt(row As Integer, baseLength As Double) As Double
        If Not Enabled Then Return baseLength
        If row <= Rows1 Then Return Len1
        If row <= Rows1 + Rows2 Then Return Len2
        Return Len3
    End Function

    ''' <summary>Самая длинная георешётка: по ней задаётся ширина засыпки.</summary>
    Public Function MaxLength(baseLength As Double) As Double
        If Not Enabled Then Return baseLength
        Dim m As Double = Len3
        If Rows1 > 0 Then m = Math.Max(m, Len1)
        If Rows2 > 0 Then m = Math.Max(m, Len2)
        Return m
    End Function

    Private Shared Function ReadLong(cs As CorridorState, key As String, fallback As Long) As Long
        Try
            Return cs.ParamsLong.Value(key)
        Catch
            Return fallback
        End Try
    End Function

    Private Shared Function ReadLength(cs As CorridorState, key As String, baseLength As Double, minLength As Double) As Double
        Dim v As Double
        Try
            v = cs.ParamsDouble.Value(key)
        Catch
            Return baseLength
        End Try
        If v < minLength Then
            Utilities.RecordError(cs, CorridorError.ValueTooSmall, SaLoc.T(key), "Geogrid")
            Return baseLength
        End If
        Return v
    End Function

End Class
