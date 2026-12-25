namespace Mimiarte.Api.Utils
{
    public enum OperationStatus { Success, NotFound, Conflict, Invalid, TooManyRequests }

    /// <summary>Résultat d'une opération du builder, traduit en code HTTP par le controller.</summary>
    public class OperationResult<T>
    {
        public OperationStatus Status { get; private init; }
        public T? Value { get; private init; }
        public string? Message { get; private init; }
        /// <summary>Code lisible par le site (ex. « PAIEMENT_MAINTENANCE ») ; null le plus souvent.</summary>
        public string? Code { get; private init; }

        public static OperationResult<T> Ok(T value) => new() { Status = OperationStatus.Success, Value = value };
        public static OperationResult<T> NotFound(string message) => new() { Status = OperationStatus.NotFound, Message = message };
        public static OperationResult<T> Conflict(string message, string? code = null) => new() { Status = OperationStatus.Conflict, Message = message, Code = code };
        public static OperationResult<T> Invalid(string message, string? code = null) => new() { Status = OperationStatus.Invalid, Message = message, Code = code };
        /// <summary>Trop d'essais (anti force brute des codes promo) : HTTP 429.</summary>
        public static OperationResult<T> TooMany(string message, string? code = null) => new() { Status = OperationStatus.TooManyRequests, Message = message, Code = code };
    }
}
