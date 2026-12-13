namespace RevitMCPCommandSet.Models.Common;

public class AIResult<T>
{
    /// <summary>
    ///     Whether it succeeded
    /// </summary>
    public bool Success { get; set; }

    /// <summary>
    ///     Message
    /// </summary>
    public string Message { get; set; }

    /// <summary>
    ///     Returned data
    /// </summary>
    public T Response { get; set; }
}