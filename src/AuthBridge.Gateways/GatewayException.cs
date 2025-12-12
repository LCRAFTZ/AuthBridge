namespace AuthBridge.Gateways;

public class GatewayException : Exception
{
    public GatewayErrorType ErrorType { get; }
    public int? HttpStatusCode { get; }
    
    public GatewayException(string message, GatewayErrorType errorType, int? httpStatusCode = null) 
        : base(message)
    {
        ErrorType = errorType;
        HttpStatusCode = httpStatusCode;
    }
}

public enum GatewayErrorType
{
    Unknown,
    RateLimited,
    Unauthorized,
    SessionExpired,
    ServerError,
    NetworkError
}
