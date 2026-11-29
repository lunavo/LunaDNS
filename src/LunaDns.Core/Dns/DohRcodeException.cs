namespace LunaDns.Core.Dns;

/// <summary>Máy DoH trả SERVFAIL/REFUSED (A4): coi là lỗi của máy đó để thử máy kế, nhưng giữ câu trả lời để trả lại nếu mọi máy đều vậy.</summary>
internal sealed class DohRcodeException(string message, byte[] response) : Exception(message)
{
    public byte[] Response { get; } = response;
}
