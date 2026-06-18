namespace backend.Models
{
    public class Form16Record
    {
        public int Id { get; set; }
        public int EmployeeId { get; set; }
        public int OrganizationId { get; set; }
        public string FinancialYear { get; set; } = string.Empty;
        public string AssessmentYear { get; set; } = string.Empty;
        public string? EmployerPAN { get; set; }
        public string? EmployerTAN { get; set; }
        public string? EmployeePAN { get; set; }
        public bool IsSignedFileUploaded { get; set; }
        public string? PdfFilePath { get; set; }
        public string? TdsDepositedJson { get; set; }
        public string? PartBDetailsJson { get; set; }
        public string? MonthlySalariesJson { get; set; }
        
        // Joined fields from query
        public string? EmployeeName { get; set; }
        public string? EmployeeCode { get; set; }
        public string? ProfilePictureUrl { get; set; }
    }

    public class SaveForm16Request
    {
        public int EmployeeId { get; set; }
        public string FinancialYear { get; set; } = string.Empty;
        public string AssessmentYear { get; set; } = string.Empty;
        public string? EmployerPAN { get; set; }
        public string? EmployerTAN { get; set; }
        public string? EmployeePAN { get; set; }
        public bool IsSignedFileUploaded { get; set; }
        public string? PdfFilePath { get; set; }
        public string? TdsDepositedJson { get; set; }
        public string? PartBDetailsJson { get; set; }
        public string? MonthlySalariesJson { get; set; }
    }

    public class Form16DraftData
    {
        public int EmployeeId { get; set; }
        public string EmployeeName { get; set; } = string.Empty;
        public string? EmployeeCode { get; set; }
        public string? EmployeePAN { get; set; }
        public string? EmployerPAN { get; set; }
        public string? EmployerTAN { get; set; }
        public string FinancialYear { get; set; } = string.Empty;
        public string AssessmentYear { get; set; } = string.Empty;
        
        // Financial aggregation
        public decimal GrossSalary { get; set; }
        public decimal Section10Exemptions { get; set; } 
        public decimal GrossSalaryAfterExemptions { get; set; }
        public decimal StandardDeduction { get; set; } = 50000m; // Default Standard Deduction in India (Rs. 50,000)
        public decimal ProfessionalTaxDeducted { get; set; }
        public decimal ProvidentFundContribution { get; set; }
        public decimal TotalTdsDeducted { get; set; }
        
        // Simplified fields
        public decimal TotalDeductions { get; set; }
        public decimal NetPay { get; set; }
        public decimal FixedGross { get; set; }
        public decimal EarnedGross { get; set; }
        public string? DeductionsBreakdown { get; set; } // JSON list of individual deduction items
        public string? MonthlySalariesJson { get; set; } // JSON list of monthly salary/deduction snapshots
    }
}
