namespace CyberNalar.Domain;

/// <summary>Pelanggaran aturan domain (docs/03 §5). Pesan ditujukan untuk ditampilkan ke analis.</summary>
public sealed class DomainRuleException : Exception
{
    public DomainRuleException()
    {
    }

    public DomainRuleException(string message)
        : base(message)
    {
    }

    public DomainRuleException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
