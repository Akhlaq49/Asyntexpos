namespace ReactPosApi.Services;

/// <summary>Business-rule violation shown to the user (HTTP 400): purchases, supplier payments, mobile stock, sales of phones</summary>
public class BusinessRuleException : Exception
{
    public BusinessRuleException(string message) : base(message) { }
}
