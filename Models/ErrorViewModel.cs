namespace Locus.Models;

public class ErrorViewModel
{
    public int StatusCode { get; set; } = 500;
    public string Title { get; set; } = "Bir şeyler ters gitti";
    public string Message { get; set; } = string.Empty;
    public string? RequestId { get; set; }
    /// <summary>Yalnızca geliştirme ortamında: gerçek hata mesajı.</summary>
    public string? Detail { get; set; }

    public bool ShowRequestId => StatusCode >= 500 && !string.IsNullOrEmpty(RequestId);
}
