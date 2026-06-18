using System;

namespace backend.Models;

public class ProfessionalTax
{
    public int PTId { get; set; }
    public string TaxName { get; set; } = string.Empty;
    public decimal FromAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public int OrganizationId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedDateTime { get; set; }
    public int? CreatedBy { get; set; }
}

public class PTMaster
{
    public int PTMasterId { get; set; }
    public int OrganizationId { get; set; }
    public string DebitCycle { get; set; } = "Monthly";
    public string? DebitMonth { get; set; }
    public int? ModifiedBy { get; set; }
    public DateTime ModifiedAt { get; set; }
}
