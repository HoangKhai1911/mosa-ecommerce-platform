namespace Ecom.Api.Common;

/// <summary>Expected, user-facing failure. The middleware maps it to a ProblemDetails response with this status.</summary>
public sealed class AppException : Exception
{
    public int Status { get; }
    public AppException(int status, string message) : base(message) => Status = status;
}
