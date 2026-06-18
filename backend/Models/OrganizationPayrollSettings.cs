using System;

namespace backend.Models;

public class OrganizationPayrollSettings
{
    public int SettingId { get; set; }
    public int OrganizationId { get; set; }
    public bool IsPFActive { get; set; }
    public bool IsESIActive { get; set; }
    public decimal PFPercentage { get; set; }
    public decimal PFCapAmount { get; set; }
    public decimal ESIPercentage { get; set; }
    public List<string> PFMasterFields { get; set; } = new();
    public List<string> ESIMasterFields { get; set; } = new();
    public int? ModifiedBy { get; set; }
    public DateTime? ModifiedAt { get; set; }
}

public class UpsertPayrollSettingsRequest
{
    public bool IsPFActive { get; set; }
    public bool IsESIActive { get; set; }
    public decimal PFPercentage { get; set; }
    public decimal PFCapAmount { get; set; }
    public decimal ESIPercentage { get; set; }
    public List<string> PFMasterFields { get; set; } = new();
    public List<string> ESIMasterFields { get; set; } = new();
}
