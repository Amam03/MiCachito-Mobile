namespace MiCachito.Mobile.Models.Entities;

/// <summary>
/// Ticket 8-23: tipo de operación que el billetero registra en Gestión → Depósitos.
/// Valores del backend (columna enum de depositos_bancarios): «Depósito» se guarda como
/// <c>efectivo</c> y «Transferencia» como <c>transferencia</c>. Cheque no aplica en Mobile.
/// Si una versión anterior de la app no envía el tipo, el backend usa <c>transferencia</c>.
/// </summary>
public static class TipoDepositoMobile
{
    public const string Deposito = "efectivo";
    public const string Transferencia = "transferencia";
    public const string Predeterminado = Transferencia;

    /// <summary>Texto visible del tipo guardado en el backend.</summary>
    public static string Etiqueta(string? tipo) => tipo switch
    {
        Deposito => "Depósito",
        Transferencia => "Transferencia",
        "cheque" => "Cheque",
        _ => "Transferencia",
    };

    /// <summary>Normaliza el valor a enviar: solo efectivo|transferencia; cualquier otro => predeterminado.</summary>
    public static string Normalizar(string? tipo) =>
        tipo == Deposito || tipo == Transferencia ? tipo : Predeterminado;
}
