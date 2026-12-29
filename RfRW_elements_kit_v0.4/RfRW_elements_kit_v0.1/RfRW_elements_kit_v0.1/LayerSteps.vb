Imports Autodesk.Civil.Runtime

''' <summary>
''' Два набора слоёв с разной высотой шага. Слои считаются снизу:
'''   набор 1 — первые «Набор 1: кол-во слоев» слоёв с высотой «Набор 1: шаг»;
'''   набор 2 — все слои выше с высотой «Шаг георешеток».
''' При нуле слоёв в наборе 1 вся стена идёт одним шагом, как раньше.
''' </summary>
Public NotInheritable Class LayerSteps

    Public Const PCount1 As String = "Набор 1: кол-во слоев"
    Public Const PStep1 As String = "Набор 1: шаг"

    Private Const Count1Default As Integer = 0
    Private Const Step1Default As Double = 0.5
    Private Const Eps As Double = 0.000000001

    Public ReadOnly Count1 As Integer
    Public ReadOnly Step1 As Double
    Public ReadOnly Step2 As Double

    Private Sub New(count1 As Integer, step1 As Double, step2 As Double)
        Me.Count1 = count1
        Me.Step1 = step1
        Me.Step2 = step2
    End Sub

    ''' <summary>Объявить параметры (в GetInputParametersImplement).</summary>
    Public Shared Sub AddInputParams(corridorState As CorridorState)
        Dim l As ParamLong = corridorState.ParamsLong.Add(PCount1, Count1Default)
        l.DisplayName = SaLoc.T(PCount1)
        Dim d As ParamDouble = corridorState.ParamsDouble.Add(PStep1, Step1Default)
        d.DisplayName = SaLoc.T(PStep1)
    End Sub

    ''' <summary>
    ''' Объявить параметры в конце DrawImplement с текущими значениями: список параметров
    ''' подсборки Civil 3D берёт из Draw (см. ReinfZones.AddDrawParams).
    ''' </summary>
    Public Shared Sub AddDrawParams(corridorState As CorridorState)
        Dim l As ParamLong = corridorState.ParamsLong.Add(PCount1, ReadCount(corridorState))
        l.DisplayName = SaLoc.T(PCount1)
        Dim d As ParamDouble = corridorState.ParamsDouble.Add(PStep1, ReadStep(corridorState))
        d.DisplayName = SaLoc.T(PStep1)
    End Sub

    ''' <summary>Прочитать наборы (в Draw). mainStep — проверенный «Шаг георешеток».</summary>
    Public Shared Function Read(corridorState As CorridorState, mainStep As Double) As LayerSteps
        Dim count1 As Integer = Math.Max(0, CInt(ReadCount(corridorState)))
        Dim step1 As Double = ReadStep(corridorState)
        If count1 > 0 AndAlso step1 <= 0 Then
            Utilities.RecordError(corridorState, CorridorError.ValueShouldNotBeLessThanOrEqualToZero, SaLoc.T(PStep1), "Geogrid")
            count1 = 0
        End If
        Return New LayerSteps(count1, step1, mainStep)
    End Function

    ''' <summary>Высота слоя row (1 — нижний).</summary>
    Public Function HeightOf(row As Integer) As Double
        Return If(row <= Count1, Step1, Step2)
    End Function

    ''' <summary>Отметка верха layers слоёв над низом стены.</summary>
    Public Function Top(layers As Integer) As Double
        If Count1 = 0 Then Return layers * Step2
        If layers <= Count1 Then Return layers * Step1
        Return Count1 * Step1 + (layers - Count1) * Step2
    End Function

    ''' <summary>Высота в слоях (дробная): обратная к Top.</summary>
    Private Function Position(height As Double) As Double
        If Count1 = 0 Then Return height / Step2
        If height <= Count1 * Step1 Then Return height / Step1
        Return Count1 + (height - Count1 * Step1) / Step2
    End Function

    ''' <summary>Ближайшее число слоёв к высоте.</summary>
    Public Function Nearest(height As Double) As Integer
        Return CInt(Position(height))
    End Function

    ''' <summary>Число целых слоёв в высоте (точность — миллиметр).</summary>
    Public Function Whole(height As Double) As Integer
        Dim p As Double = Position(Math.Round(height, 3))
        Return CInt(Math.Truncate(p + Math.Sign(p) * Eps))
    End Function

    ''' <summary>Число целых слоёв между верхом layers слоёв и высотой (со знаком).</summary>
    Public Function WholeBetween(layers As Integer, height As Double) As Integer
        Dim p As Double = Position(Math.Round(height, 3)) - layers
        Return CInt(Math.Truncate(p + Math.Sign(p) * Eps))
    End Function

    ''' <summary>Превышение высоты над ближайшим снизу (по модулю) стыком слоёв.</summary>
    Public Function Remainder(height As Double) As Double
        Return height - Top(CInt(Math.Truncate(Position(height))))
    End Function

    Private Shared Function ReadCount(cs As CorridorState) As Long
        Try
            Return cs.ParamsLong.Value(PCount1)
        Catch
            Return Count1Default
        End Try
    End Function

    Private Shared Function ReadStep(cs As CorridorState) As Double
        Try
            Return cs.ParamsDouble.Value(PStep1)
        Catch
            Return Step1Default
        End Try
    End Function

End Class
