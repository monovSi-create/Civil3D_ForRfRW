''' <summary>
''' Коды для подсчёта материалов плагином (MSE_MATERIALS).
'''
''' Соглашение: элемент с кодом "quantity" считается; материал — его ПЕРВЫЙ код, поэтому
''' служебные коды только дописываются после существующих (стили, поверхности и линии
''' коридора по прежним кодам не меняются). Связь — плоский материал (м²), форма —
''' объёмный (м³), точка — линейный (м). "level_N" — ярус, начиная с 1.
''' Точка "quantityLength" того же уровня даёт продольную длину плоского материала;
''' ставится на ближний к оси конец элемента (плагин берёт ту, что ближе к связям материала).
'''
''' Ярусы в стенах: уровень N = слой засыпки и георешётка на его верху, то есть
''' нижний слой и георешётка 1 — уровень 1, слой i (над решёткой i) — уровень i + 1.
''' </summary>
Public Module QtyCodes

    Public Const Quantity As String = "quantity"
    Public Const QuantityLength As String = "quantityLength"

    ''' <summary>Коды считаемого элемента: исходный код + quantity (+ level_N при level > 0).</summary>
    Public Function Qty(ByVal code As String, Optional ByVal level As Integer = 0) As String()
        Return Qty(New String() {code}, level)
    End Function

    Public Function Qty(ByVal codes As String(), Optional ByVal level As Integer = 0) As String()
        Return Append(codes, Quantity, level)
    End Function

    ''' <summary>Коды точки продольной длины: исходные + quantityLength (+ level_N).</summary>
    Public Function QtyLen(ByVal code As String, Optional ByVal level As Integer = 0) As String()
        Return QtyLen(New String() {code}, level)
    End Function

    Public Function QtyLen(ByVal codes As String(), Optional ByVal level As Integer = 0) As String()
        Return Append(codes, QuantityLength, level)
    End Function

    Private Function Append(ByVal codes As String(), ByVal service As String, ByVal level As Integer) As String()
        Dim list As New List(Of String)
        If codes IsNot Nothing Then
            For Each c As String In codes
                If Not String.IsNullOrEmpty(c) Then list.Add(c)
            Next
        End If
        list.Add(service)
        If level > 0 Then list.Add("level_" & level.ToString())
        Return list.ToArray()
    End Function

End Module
