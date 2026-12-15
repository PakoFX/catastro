using Catastro.Api.Infra;

namespace Catastro.Api.Dominio.Pagos;

internal sealed class ResultadoCargoDesconocido : Exception { }
internal sealed class IntentoCargoPendiente : Exception { }

internal static class RechazoTarjeta
{
    internal static bool Confirmado(ErrorOpenpay error) => error.HttpCode is 400 or 402 or 412 or 422 &&
        error.ErrorCode is 1003 or 1007 or 2004 or 2005 or 2006 or 2009 or 2010 or 2011
            or 3001 or 3002 or 3003 or 3004 or 3005 or 3006 or 3008 or 3009 or 3010 or 3011 or 3012;

    internal static string Mensaje(int? codigo) => codigo switch
    {
        2004 => "Revisa el número de la tarjeta.",
        2005 or 3002 => "La tarjeta está vencida.",
        2006 or 2009 => "Revisa el CVV de la tarjeta.",
        2010 => "La autenticación 3D Secure no se completó.",
        2011 or 3008 => "Esta tarjeta no admite este tipo de pago.",
        3001 => "El banco rechazó la tarjeta. Consulta con tu banco o usa otra.",
        3003 => "La tarjeta no tiene fondos suficientes.",
        1003 => "Los datos del pago con tarjeta son inválidos.",
        _ => "El pago con tarjeta fue rechazado. Consulta con tu banco o usa otra tarjeta.",
    };
}
