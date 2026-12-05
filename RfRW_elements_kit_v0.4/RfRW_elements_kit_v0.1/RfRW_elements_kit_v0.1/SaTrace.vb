Imports System.IO
Imports System.Text
Imports Autodesk.Civil.Runtime

''' <summary>
''' Журнал элементов конструкции: %APPDATA%\MSE\SubassemblyTrace.log.
''' Пишет каждый вызов GetInputParameters (какие параметры подсборка объявила Civil 3D)
''' и исключения, которые SATemplate иначе глотает молча. Нужен, чтобы отличить
''' «параметр не объявлен» от «Civil 3D не спросил подсборку заново».
''' Журнал не должен ломать подсборку: любые ошибки записи игнорируются.
''' </summary>
Public NotInheritable Class SaTrace

    Private Const MaxBytes As Long = 2 * 1024 * 1024

    Private Sub New()
    End Sub

    Public Shared Sub Write(line As String)
        Try
            Dim dir As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MSE")
            Directory.CreateDirectory(dir)
            Dim file As String = Path.Combine(dir, "SubassemblyTrace.log")
            Dim info As New FileInfo(file)
            If info.Exists AndAlso info.Length > MaxBytes Then info.Delete()
            Dim asm = GetType(SaTrace).Assembly
            Dim stamp As String = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") &
                " [" & IO.File.GetLastWriteTime(asm.Location).ToString("yyyy-MM-dd HH:mm") & " " & asm.Location & "] "
            IO.File.AppendAllText(file, stamp & line & Environment.NewLine, Encoding.UTF8)
        Catch
        End Try
    End Sub

    ''' <summary>Записать ключи объявленных параметров по типам.</summary>
    Public Shared Sub Params(subassembly As String, cs As CorridorState)
        Try
            Dim sb As New StringBuilder()
            sb.Append(subassembly).Append(" GetInputParameters, lang=").Append(If(SaLoc.IsRussian, "ru", "en"))
            sb.Append(" | Double: ")
            For Each p As ParamDouble In cs.ParamsDouble
                sb.Append(p.Key).Append("; ")
            Next
            sb.Append("| Long: ")
            For Each p As ParamLong In cs.ParamsLong
                sb.Append(p.Key).Append("; ")
            Next
            sb.Append("| Bool: ")
            For Each p As ParamBool In cs.ParamsBool
                sb.Append(p.Key).Append("; ")
            Next
            sb.Append("| String: ")
            For Each p As ParamString In cs.ParamsString
                sb.Append(p.Key).Append("; ")
            Next
            Write(sb.ToString())
        Catch e As System.Exception
            Write(subassembly & " trace failed: " & e.Message)
        End Try
    End Sub

End Class
