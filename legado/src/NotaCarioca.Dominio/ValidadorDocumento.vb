Imports System
Imports System.Text

Public Class ValidadorDocumento

    Public Shared Function SomenteDigitos(ByVal doc As String) As String
        If doc Is Nothing Then Return ""
        Dim sb As New StringBuilder()
        For Each c As Char In doc
            If Char.IsDigit(c) Then sb.Append(c)
        Next
        Return sb.ToString()
    End Function

    Public Shared Function ParaNumero(ByVal doc As String) As Long
        Dim d As String = SomenteDigitos(doc)
        If d = "" Then Return 0
        Return CLng(d)
    End Function

    Public Shared Function ValidarCpf(ByVal doc As String) As Boolean
        Dim d As String = SomenteDigitos(doc)
        If d.Length <> 11 Then Return False
        If Not IsNumeric(d) Then Return False
        If TodosIguais(d) Then Return False

        Dim soma As Integer = 0
        For i As Integer = 0 To 8
            soma += CInt(d.Substring(i, 1)) * (10 - i)
        Next
        Dim dv1 As Integer = (soma * 10) Mod 11
        If dv1 = 10 Then dv1 = 0
        If dv1 <> CInt(d.Substring(9, 1)) Then Return False

        soma = 0
        For i As Integer = 0 To 9
            soma += CInt(d.Substring(i, 1)) * (11 - i)
        Next
        Dim dv2 As Integer = (soma * 10) Mod 11
        If dv2 = 10 Then dv2 = 0
        Return dv2 = CInt(d.Substring(10, 1))
    End Function

    Public Shared Function NormalizarCpfOuCnpj(ByVal doc As String) As String
        If doc Is Nothing Then Return ""
        Dim texto As String = doc.Trim().Replace(".", "").Replace("/", "").Replace("-", "")
        Dim temLetra As Boolean = False
        Dim temEspaco As Boolean = False
        For Each c As Char In texto
            If EhDigito(c) Then Continue For
            Dim codigo As Integer = AscW(c)
            If (codigo >= 65 AndAlso codigo <= 90) OrElse (codigo >= 97 AndAlso codigo <= 122) Then
                temLetra = True
            ElseIf Char.IsWhiteSpace(c) Then
                temEspaco = True
            Else
                Return ""
            End If
        Next
        If temEspaco Then Return If(temLetra, "", SomenteDigitos(texto))
        Return texto.ToUpperInvariant()
    End Function

    Public Shared Function ValidarCnpj(ByVal doc As String) As Boolean
        Dim d As String = NormalizarCpfOuCnpj(doc)
        If d.Length <> 14 OrElse TodosIguais(d) Then Return False
        If Not EhDigito(d(12)) OrElse Not EhDigito(d(13)) Then Return False

        Return DigitoCnpj(d, 12) = AscW(d(12)) - 48 AndAlso
               DigitoCnpj(d, 13) = AscW(d(13)) - 48
    End Function

    Private Shared Function DigitoCnpj(ByVal documento As String, ByVal quantidade As Integer) As Integer
        Dim soma As Integer = 0
        For i As Integer = quantidade - 1 To 0 Step -1
            Dim peso As Integer = 2 + ((quantidade - 1 - i) Mod 8)
            soma += (AscW(documento(i)) - 48) * peso
        Next
        Dim resto As Integer = soma Mod 11
        Return If(resto < 2, 0, 11 - resto)
    End Function

    Private Shared Function EhDigito(ByVal c As Char) As Boolean
        Dim codigo As Integer = AscW(c)
        Return codigo >= 48 AndAlso codigo <= 57
    End Function

    Public Shared Function ValidarCpfOuCnpj(ByVal doc As String) As Boolean
        Dim d As String = NormalizarCpfOuCnpj(doc)
        If d.Length = 11 Then Return ValidarCpf(d)
        If d.Length = 14 Then Return ValidarCnpj(d)
        Return False
    End Function

    Public Shared Function ValidarCpfOuCnpj(ByVal doc As String, ByVal ehCnpj As Boolean) As Boolean
        If ehCnpj Then Return ValidarCnpj(doc)
        Dim d As String = NormalizarCpfOuCnpj(doc)
        Return d.Length = 11 AndAlso ValidarCpf(d)
    End Function

    Private Shared Function TodosIguais(ByVal d As String) As Boolean
        For i As Integer = 1 To d.Length - 1
            If d(i) <> d(0) Then Return False
        Next
        Return True
    End Function

End Class
