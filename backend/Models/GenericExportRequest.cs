namespace backend.Models;

public class GenericExportRequest
{
    public int? OrganizationId { get; set; }
    public List<int>? Ids { get; set; }
    public string? Type { get; set; }
    public string? FromDate { get; set; }
    public string? ToDate { get; set; }
    public int? Year { get; set; }
    public string? SearchQuery { get; set; }
    public string? Form { get; set; }
}
