using ClosedXML.Excel;
using Microsoft.Reporting.NETCore;
using backend.Models;
using backend.Data;
using System.Data;
using System.Text;
using System.Reflection;
using Newtonsoft.Json;
using Dapper;


namespace backend.Services
{
    public class ExportService
    {
        // Switch between "Pay_Slip.rdlc" and "Pay_Slip_V2.rdlc" here
        public const string PaySlipTemplate = "Pay_Slip_V2.rdlc";

        private readonly DataBaseConnection _db;
        private readonly Microsoft.Extensions.Logging.ILogger<ExportService> _logger;

        public ExportService(DataBaseConnection db, Microsoft.Extensions.Logging.ILogger<ExportService> logger)
        {
            _db = db;
            _logger = logger;
        }

        public byte[] GenerateFormVIPdf(List<Employee> employees, List<HolidayWithAssignments> holidays, Organization org, int? year, DateTime? startDate, DateTime? endDate)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

            var dt = new DataTable();
            dt.TableName = "FormVIDataSet";
            dt.Columns.Add("OrgName");
            dt.Columns.Add("OrgAddress");
            dt.Columns.Add("Year");
            dt.Columns.Add("SlNo");
            dt.Columns.Add("EmpName");
            dt.Columns.Add("TicketOrFatherName");
            dt.Columns.Add("HolidayName");
            dt.Columns.Add("HolidayDate");
            dt.Columns.Add("HolidayOrder", typeof(int));
            dt.Columns.Add("Status");
            dt.Columns.Add("Remarks");

            // Fetch manual status overrides
            using var conn = _db.CreateConnection();
            var statusOverrides = conn.Query<EmployeeHolidayStatus>(
                "SELECT id as Id, organization_id as OrganizationId, employee_id as EmployeeId, holiday_id as HolidayId, status as Status, remarks as Remarks FROM EmployeeHolidayStatus WHERE organization_id = @OrgId",
                new { OrgId = org.Id }
            ).ToDictionary(s => $"{s.EmployeeId}_{s.HolidayId}");

            var activeHolidays = holidays.Where(h => {
                if (h.HolidayDate == null) return false;
                var hDate = h.HolidayDate.Value;
                if (year != null && hDate.Year != year) return false;
                if (startDate != null && hDate < startDate) return false;
                if (endDate != null && hDate > endDate) return false;
                return true;
            }).OrderBy(h => h.HolidayDate).ToList();

            int serial = 1;
            foreach (var emp in employees)
            {
                int hOrder = 1;
                foreach (var h in activeHolidays)
                {
                    var row = dt.NewRow();
                    row["OrgName"] = org.Name;
                    row["OrgAddress"] = (org.Address ?? "").Replace(",", ", ");
                    row["Year"] = year?.ToString() ?? DateTime.Now.Year.ToString();
                    row["SlNo"] = serial.ToString();
                    row["EmpName"] = emp.Name;
                    row["TicketOrFatherName"] = emp.FatherOrSpouse ?? emp.EmployeeCode ?? "";
                    row["HolidayName"] = h.HolidayName ?? "";
                    row["HolidayDate"] = h.HolidayDate?.ToString("dd.MM.yy") ?? "";
                    row["HolidayOrder"] = hOrder++;

                    // Check for manual override first
                    string status = "";
                    string remarks = "";
                    var key = $"{emp.Id}_{h.HolidayID}";
                    
                    if (statusOverrides.TryGetValue(key, out var overrideStatus))
                    {
                        status = overrideStatus.Status;
                        remarks = overrideStatus.Remarks ?? "";
                    }
                    else
                    {
                        // Default Eligibility check
                        bool isEligible = h.AssignmentType == "All" || (h.Assignments?.Any(a => 
                            (a.TargetType == "Department" && a.TargetId == emp.DepartmentId) ||
                            (a.TargetType == "Designation" && a.TargetId == emp.DesignationId) ||
                            (a.TargetType == "Employee" && a.TargetId == emp.Id)
                        ) ?? false);
                        status = isEligible ? "H" : "";
                    }

                    row["Status"] = status;
                    row["Remarks"] = remarks;
                    dt.Rows.Add(row);
                }
                serial++;
            }

            var reportPath = Path.Combine(Directory.GetCurrentDirectory(), "ReportTemplate", "Form_VI.rdlc");
            using var localReport = new LocalReport();
            localReport.ReportPath = reportPath;
            localReport.DataSources.Add(new ReportDataSource("FormVIDataSet", dt));

            return localReport.Render("PDF");
        }

        public byte[] GenerateFormVIExcel(List<Employee> employees, List<HolidayWithAssignments> holidays, Organization org, int? year, DateTime? startDate, DateTime? endDate)
        {
            using (var workbook = new XLWorkbook())
            {
                var worksheet = workbook.Worksheets.Add("Form VI");
                int currentRow = 1;

                var activeHolidays = holidays.Where(h => {
                    if (h.HolidayDate == null) return false;
                    var hDate = h.HolidayDate.Value;
                    if (year != null && hDate.Year != year) return false;
                    if (startDate != null && hDate < startDate) return false;
                    if (endDate != null && hDate > endDate) return false;
                    return true;
                }).OrderBy(h => h.HolidayDate).ToList();

                // Fetch manual status overrides
                using var conn = _db.CreateConnection();
                var statusOverrides = conn.Query<EmployeeHolidayStatus>(
                    "SELECT id as Id, organization_id as OrganizationId, employee_id as EmployeeId, holiday_id as HolidayId, status as Status, remarks as Remarks FROM EmployeeHolidayStatus WHERE organization_id = @OrgId",
                    new { OrgId = org.Id }
                ).ToDictionary(s => $"{s.EmployeeId}_{s.HolidayId}");

                int totalCols = 4 + activeHolidays.Count;

                // Legend
                worksheet.Cell(currentRow, 1).Value = "To be marked as follows: 'H' for holidays allowed, 'W/D' for work on double wages, 'W/H' for work with substituted holiday, 'N/E' if not eligible for wages";
                worksheet.Range(currentRow, 1, currentRow, totalCols).Merge().Style.Font.FontSize = 8;
                currentRow++;

                // Title
                worksheet.Cell(currentRow, 1).Value = "Form No. VI - Register of National & Festival Holidays";
                worksheet.Range(currentRow, 1, currentRow, totalCols).Merge().Style.Font.Bold = true;
                worksheet.Range(currentRow, 1, currentRow, totalCols).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                currentRow++;

                worksheet.Cell(currentRow, 1).Value = "For the Year " + (year?.ToString() ?? DateTime.Now.Year.ToString());
                worksheet.Range(currentRow, 1, currentRow, totalCols).Merge().Style.Font.Bold = true;
                worksheet.Range(currentRow, 1, currentRow, totalCols).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                currentRow++;

                // Org Info
                worksheet.Cell(currentRow, 1).Value = org.Name + " - " + org.Address;
                worksheet.Range(currentRow, 1, currentRow, totalCols).Merge().Style.Font.Italic = true;
                worksheet.Range(currentRow, 1, currentRow, totalCols).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                currentRow += 2;

                // Headers - Row 1: Names, Row 2: Dates, Row 3: SlNo
                worksheet.Cell(currentRow, 1).Value = "Sl.No";
                worksheet.Cell(currentRow, 2).Value = "Name of the Employee";
                worksheet.Cell(currentRow, 3).Value = "Ticket No / Father's Name";
                
                for (int i = 0; i < activeHolidays.Count; i++)
                {
                    worksheet.Cell(currentRow, 4 + i).Value = activeHolidays[i].HolidayName;
                    worksheet.Cell(currentRow + 1, 4 + i).Value = activeHolidays[i].HolidayDate?.ToString("dd.MM.yy");
                    worksheet.Cell(currentRow + 2, 4 + i).Value = (i + 1).ToString();
                }
                worksheet.Cell(currentRow, 4 + activeHolidays.Count).Value = "Remarks";

                var headerRange = worksheet.Range(currentRow, 1, currentRow + 2, totalCols);
                headerRange.Style.Font.Bold = true;
                headerRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                headerRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                headerRange.Style.Fill.BackgroundColor = XLColor.LightGray;
                headerRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                headerRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
                currentRow += 3;

                int serial = 1;
                foreach (var emp in employees)
                {
                    worksheet.Cell(currentRow, 1).Value = serial++;
                    worksheet.Cell(currentRow, 2).Value = emp.Name;
                    worksheet.Cell(currentRow, 3).Value = emp.FatherOrSpouse ?? emp.EmployeeCode ?? "";

                    for (int i = 0; i < activeHolidays.Count; i++)
                    {
                        var h = activeHolidays[i];
                        var key = $"{emp.Id}_{h.HolidayID}";
                        string status = "";
                        
                        if (statusOverrides.TryGetValue(key, out var o))
                        {
                            status = o.Status;
                        }
                        else
                        {
                            bool isEligible = h.AssignmentType == "All" || (h.Assignments?.Any(a => 
                                (a.TargetType == "Department" && a.TargetId == emp.DepartmentId) ||
                                (a.TargetType == "Designation" && a.TargetId == emp.DesignationId) ||
                                (a.TargetType == "Employee" && a.TargetId == emp.Id)
                            ) ?? false);
                            status = isEligible ? "H" : "";
                        }
                        worksheet.Cell(currentRow, 4 + i).Value = status;
                    }
                    worksheet.Cell(currentRow, 4 + activeHolidays.Count).Value = "";
                    currentRow++;
                }

                worksheet.Columns().AdjustToContents();
                worksheet.Range(currentRow - serial + 1, 1, currentRow - 1, totalCols).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                worksheet.Range(currentRow - serial + 1, 1, currentRow - 1, totalCols).Style.Border.InsideBorder = XLBorderStyleValues.Thin;

                using (var stream = new MemoryStream())
                {
                    workbook.SaveAs(stream);
                    return stream.ToArray();
                }
            }
        }

        public byte[] GenerateEmployeesExcel(List<Employee> employees, List<OrganizationFieldAccess> fields, string organizationName)
        {
            using (var workbook = new XLWorkbook())
            {
                var worksheet = workbook.Worksheets.Add("Employees");
                int currentRow = 1;

                // Sort fields by Section and then by FieldOrder to match the form's flow
                var visibleFields = fields.Where(f => f.IsVisible)
                    .OrderBy(f => GetSectionOrder(f.FieldMetadata?.SectionName))
                    .ThenBy(f => f.FieldMetadata?.FieldOrder ?? 0)
                    .ToList();

                int totalCols = visibleFields.Count + 1; // +1 for Status column

                // Header — Status always first
                worksheet.Cell(currentRow, 1).Value = "Status";
                for (int i = 0; i < visibleFields.Count; i++)
                {
                    worksheet.Cell(currentRow, i + 2).Value = visibleFields[i].CustomLabel ?? visibleFields[i].FieldMetadata?.DisplayLabel ?? visibleFields[i].FieldMetadata?.FieldKey ?? "Field";
                }

                var headerRange = worksheet.Range(1, 1, 1, Math.Max(totalCols, 1));
                headerRange.Style.Font.Bold = true;
                headerRange.Style.Fill.BackgroundColor = XLColor.LightGray;

                // Data
                foreach (var emp in employees)
                {
                    currentRow++;
                    // Status cell — color-coded
                    var statusCell = worksheet.Cell(currentRow, 1);
                    statusCell.Value = emp.Status ?? "Active";
                    statusCell.Style.Font.Bold = true;
                    statusCell.Style.Font.FontColor = string.Equals(emp.Status, "Inactive", StringComparison.OrdinalIgnoreCase)
                        ? XLColor.Red
                        : XLColor.DarkGreen;

                    for (int i = 0; i < visibleFields.Count; i++)
                    {
                        worksheet.Cell(currentRow, i + 2).Value = GetFieldValue(emp, visibleFields[i]);
                    }
                }

                worksheet.Columns().AdjustToContents();

                using (var stream = new MemoryStream())
                {
                    workbook.SaveAs(stream);
                    return stream.ToArray();
                }
            }
        }

        private static int GetSectionOrder(string? sectionName)
        {
            if (string.IsNullOrEmpty(sectionName)) return 99;
            return sectionName.Trim() switch
            {
                "Personal Information" => 1,
                "Bank Account Details" => 2,
                "Contact Info" => 3,
                "Exit Details & Remarks" => 4,
                _ => 10
            };
        }

        public byte[] GenerateEmployeesPdf(List<Employee> employees, Organization org, List<OrganizationFieldAccess> fields, string? formTemplate = null)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

            var dt = new DataTable();
            dt.TableName = "EmployeeDataSet";
            dt.Columns.Add("OrgName");
            dt.Columns.Add("OrgAddress");
            dt.Columns.Add("SlNo");
            dt.Columns.Add("Name");
            dt.Columns.Add("EmpCode");
            dt.Columns.Add("Gender");
            dt.Columns.Add("FatherSpouse");
            dt.Columns.Add("DOB");
            dt.Columns.Add("JoiningDate");
            dt.Columns.Add("Designation");
            dt.Columns.Add("PresentAddress");
            dt.Columns.Add("PermanentAddress");
            dt.Columns.Add("PFNo");
            dt.Columns.Add("ESICNo");
            dt.Columns.Add("AadharNo");
            dt.Columns.Add("Days80Date");
            dt.Columns.Add("PermanentDate");
            dt.Columns.Add("Suspension");
            dt.Columns.Add("AccNo");
            dt.Columns.Add("BankName");
            dt.Columns.Add("BranchName");
            dt.Columns.Add("IfscCode");
            dt.Columns.Add("Mobile");
            dt.Columns.Add("Email");
            dt.Columns.Add("ExitDate");
            dt.Columns.Add("ExitReason");
            dt.Columns.Add("Remarks");
            dt.Columns.Add("Status");
            dt.Columns.Add("AdditionalData");
            dt.Columns.Add("Photo", typeof(byte[]));
            dt.Columns.Add("Signature", typeof(byte[]));

            int serial = 1;
            foreach (var emp in employees)
            {
                var row = dt.NewRow();
                row["OrgName"] = org.Name;
                row["OrgAddress"] = org.Address ?? "";
                row["SlNo"] = serial++.ToString();
                
                row["Name"] = IsVisible(fields, "name") ? GetFieldValue(emp, fields, "name") : null;
                row["EmpCode"] = (IsVisible(fields, "employeeCode") || IsVisible(fields, "empCode")) ? GetFieldValue(emp, fields, "employeeCode") : null;
                row["Gender"] = IsVisible(fields, "gender") ? GetFieldValue(emp, fields, "gender") : null;
                row["FatherSpouse"] = (IsVisible(fields, "fatherOrSpouse") || IsVisible(fields, "fatherName")) ? GetFieldValue(emp, fields, "fatherOrSpouse") : null;
                row["DOB"] = (IsVisible(fields, "dateOfBirth") || IsVisible(fields, "dob")) ? GetFieldValue(emp, fields, "dateOfBirth") : null;
                row["JoiningDate"] = (IsVisible(fields, "joiningDate") || IsVisible(fields, "dateOfJoining")) ? GetFieldValue(emp, fields, "joiningDate") : null;
                
                var desig = IsVisible(fields, "designation") ? GetFieldValue(emp, fields, "designation") : null;
                var dept = IsVisible(fields, "department") ? GetFieldValue(emp, fields, "department") : null;
                row["Designation"] = (desig != null && dept != null && dept != "--") ? $"{desig} ({dept})" : (desig ?? dept);

                row["PresentAddress"] = IsVisible(fields, "presentAddress") ? GetFieldValue(emp, fields, "presentAddress") : null;
                row["PermanentAddress"] = IsVisible(fields, "permanentAddress") ? GetFieldValue(emp, fields, "permanentAddress") : null;
                row["PFNo"] = (IsVisible(fields, "employeePfNo") || IsVisible(fields, "pfNo")) ? GetFieldValue(emp, fields, "employeePfNo") : null;
                row["ESICNo"] = (IsVisible(fields, "employeeEsicNo") || IsVisible(fields, "esicNo")) ? GetFieldValue(emp, fields, "employeeEsicNo") : null;
                row["AadharNo"] = (IsVisible(fields, "employeeAadharNo") || IsVisible(fields, "aadharNo")) ? GetFieldValue(emp, fields, "employeeAadharNo") : null;
                row["Days80Date"] = IsVisible(fields, "days80ServiceCompletionDate") ? GetFieldValue(emp, fields, "days80ServiceCompletionDate") : null;
                row["PermanentDate"] = IsVisible(fields, "permanentAppointmentDate") ? GetFieldValue(emp, fields, "permanentAppointmentDate") : null;
                row["Suspension"] = IsVisible(fields, "periodOfSuspension") ? GetFieldValue(emp, fields, "periodOfSuspension") : null;
                
                row["AccNo"] = (IsVisible(fields, "bankAccountNumber") || IsVisible(fields, "accountNumber")) ? GetFieldValue(emp, fields, "accountNumber") : null;
                row["BankName"] = (IsVisible(fields, "bankName") || IsVisible(fields, "bank")) ? GetFieldValue(emp, fields, "bankName") : null;
                row["BranchName"] = (IsVisible(fields, "bankBranch") || IsVisible(fields, "branch") || IsVisible(fields, "branchName")) ? GetFieldValue(emp, fields, "branchName") : null;
                row["IfscCode"] = (IsVisible(fields, "bankIfsc") || IsVisible(fields, "ifsc") || IsVisible(fields, "ifscCode")) ? GetFieldValue(emp, fields, "ifscCode") : null;

                row["Mobile"] = IsVisible(fields, "mobile") ? GetFieldValue(emp, fields, "mobile") : null;
                row["Email"] = IsVisible(fields, "email") ? GetFieldValue(emp, fields, "email") : null;
                row["ExitDate"] = (IsVisible(fields, "dateOfExit") || IsVisible(fields, "exitDate")) ? GetFieldValue(emp, fields, "dateOfExit") : null;
                row["ExitReason"] = (IsVisible(fields, "reasonForExit") || IsVisible(fields, "exitReason")) ? GetFieldValue(emp, fields, "reasonForExit") : null;
                row["Remarks"] = IsVisible(fields, "remarks") ? GetFieldValue(emp, fields, "remarks") : null;
                row["Status"] = emp.Status ?? "Active";

                var mappedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) 
                { 
                    "name", "employeeCode", "empCode", "gender", "fatherOrSpouse", "fatherName", "dateOfBirth", "dob", "joiningDate", "dateOfJoining", 
                    "designation", "department", "presentAddress", "permanentAddress", "employeePfNo", "pfNo", 
                    "employeeEsicNo", "esicNo", "employeeAadharNo", "aadharNo", "days80ServiceCompletionDate", 
                    "permanentAppointmentDate", "periodOfSuspension", "bankAccountNumber", "accountNumber", 
                    "bankName", "bank", "accountHolderName", "bankBranch", "branch", "branchName", "bankIfsc", "ifsc", "ifscCode",
                    "mobile", "email", "dateOfExit", "exitDate", "reasonForExit", "exitReason", "remarks"
                };

                var additionalInfo = new StringBuilder();
                var surplusFields = fields.Where(f => f.IsVisible && f.FieldMetadata != null && !mappedKeys.Contains(f.FieldMetadata.FieldKey)).ToList();
                foreach (var f in surplusFields)
                {
                    var val = GetFieldValue(emp, f);
                    if (val != "--") additionalInfo.AppendLine($"{f.CustomLabel ?? f.FieldMetadata?.DisplayLabel}: {val}");
                }
                row["AdditionalData"] = additionalInfo.Length > 0 ? additionalInfo.ToString() : null;

                row["Photo"] = (object?)GetImageBytes(emp.ProfilePictureUrl) ?? DBNull.Value;
                row["Signature"] = (object?)GetImageBytes(emp.SignatureImageUrl) ?? DBNull.Value;
                
                dt.Rows.Add(row);
            }

            var templateName = formTemplate == "12" ? "Form_12.rdlc" : "Form_U.rdlc";
            var reportPath = Path.Combine(Directory.GetCurrentDirectory(), "ReportTemplate", templateName);
            if (!File.Exists(reportPath)) throw new FileNotFoundException($"Report template not found at {reportPath}");

            using var localReport = new LocalReport();
            localReport.ReportPath = reportPath;
            localReport.DataSources.Add(new ReportDataSource("EmployeeDataSet", dt));

            return localReport.Render("PDF");
        }

        private string GetFieldValue(Employee emp, List<OrganizationFieldAccess> fields, string key)
        {
            var fa = fields.FirstOrDefault(f => string.Equals(f.FieldMetadata?.FieldKey, key, StringComparison.OrdinalIgnoreCase));
            if (fa == null) return "--";
            return GetFieldValue(emp, fa);
        }

        private bool IsVisible(List<OrganizationFieldAccess> fields, string key)
        {
            return fields.Any(f => f.IsVisible && string.Equals(f.FieldMetadata?.FieldKey, key, StringComparison.OrdinalIgnoreCase));
        }

        private byte[]? GetImageBytes(string? relativeUrl)
        {
            if (string.IsNullOrEmpty(relativeUrl)) return null;
            try
            {
                var path = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", relativeUrl.TrimStart('/'));
                if (File.Exists(path)) return File.ReadAllBytes(path);
            }
            catch { }
            return null;
        }

        private string GetFieldValue(Employee emp, OrganizationFieldAccess fieldAccess)
        {
            var meta = fieldAccess.FieldMetadata;
            if (meta == null) return "--";

            var fieldKey = meta.FieldKey;
            
            if (fieldKey.Equals("name", StringComparison.OrdinalIgnoreCase))
                return (string.IsNullOrEmpty(emp.Salutation) ? emp.Name : (emp.Salutation + " " + emp.Name)).Trim();

            if (fieldKey.Equals("bankName", StringComparison.OrdinalIgnoreCase))
                return emp.BankDetails?.AccountHolderName ?? "--";

            if (fieldKey.Equals("bankAccountNumber", StringComparison.OrdinalIgnoreCase) || fieldKey.Equals("accountNumber", StringComparison.OrdinalIgnoreCase)) 
                return emp.BankDetails?.AccountNumber?.ToString() ?? "--";
            if (fieldKey.Equals("bankBranch", StringComparison.OrdinalIgnoreCase) || fieldKey.Equals("branch", StringComparison.OrdinalIgnoreCase) || fieldKey.Equals("branchName", StringComparison.OrdinalIgnoreCase)) 
                return emp.BankDetails?.Branch ?? "--";
            if (fieldKey.Equals("bankIfsc", StringComparison.OrdinalIgnoreCase) || fieldKey.Equals("ifsc", StringComparison.OrdinalIgnoreCase) || fieldKey.Equals("ifscCode", StringComparison.OrdinalIgnoreCase)) 
                return emp.BankDetails?.Ifsc ?? "--";

            var prop = typeof(Employee).GetProperty(fieldKey, BindingFlags.IgnoreCase | BindingFlags.Public | BindingFlags.Instance);
            if (prop != null)
            {
                var val = prop.GetValue(emp);
                if (val is DateTime dt) return dt.ToString("dd-MM-yyyy");
                var valStr = val?.ToString();
                if (!string.IsNullOrEmpty(valStr)) return valStr;
                return "--";
            }

            if (!string.IsNullOrEmpty(emp.CustomFieldsJson))
            {
                try 
                {
                    var customData = JsonConvert.DeserializeObject<Dictionary<string, string>>(emp.CustomFieldsJson);
                    if (customData != null && customData.ContainsKey(fieldKey))
                    {
                        var customVal = customData[fieldKey];
                        if (!string.IsNullOrEmpty(customVal)) return customVal;
                    }
                } 
                catch { }
            }
            return "--";
        }

        public byte[] GenerateMustorRollsPdf(List<MustorRollRecord> records, Organization org)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

            var dt = new DataTable();
            dt.TableName = "MustorDataSet";
            dt.Columns.Add("OrgName");
            dt.Columns.Add("OrgAddress");
            dt.Columns.Add("SlNo");
            dt.Columns.Add("WomanName");
            dt.Columns.Add("Age");
            dt.Columns.Add("HusbandOrFatherName");
            dt.Columns.Add("NatureOfWork");
            dt.Columns.Add("DateOfEmployment");
            dt.Columns.Add("AttendanceText");
            dt.Columns.Add("NoticePregnancyDate");
            dt.Columns.Add("NoticeDeliveryDate");
            dt.Columns.Add("ProofBirthDate");
            dt.Columns.Add("ProofDeathDate");
            dt.Columns.Add("AdvanceAmount");
            dt.Columns.Add("AdvanceDate");
            dt.Columns.Add("SubsequentAmount");
            dt.Columns.Add("SubsequentDate");
            dt.Columns.Add("BonusAmount");
            dt.Columns.Add("LeaveWagesSec9");
            dt.Columns.Add("LeaveWagesSec10");
            dt.Columns.Add("Remarks");

            int serial = 1;
            foreach (var rec in records)
            {
                var row = dt.NewRow();
                row["OrgName"] = org.Name;
                row["OrgAddress"] = org.Address ?? "";
                row["SlNo"] = serial++.ToString();
                row["WomanName"] = rec.WomanName;
                row["Age"] = rec.Age?.ToString() ?? "";
                row["HusbandOrFatherName"] = rec.HusbandOrFatherName ?? "";
                row["NatureOfWork"] = rec.NatureOfWork ?? "";
                row["DateOfEmployment"] = rec.DateOfEmployment?.ToString("dd-MM-yyyy") ?? "";
                
                var attendanceText = "";
                if (!string.IsNullOrEmpty(rec.AttendanceJson))
                {
                    try
                    {
                        var attList = JsonConvert.DeserializeObject<List<MustorAttendanceRow>>(rec.AttendanceJson);
                        if (attList != null)
                        {
                            foreach (var att in attList) attendanceText += $"{att.MonthYear,-15} {att.DaysEmployed ?? 0,5} {(att.DaysLaidOff ?? 0),12} {(att.DaysNotEmployed ?? 0),12}\n";
                        }
                    }
                    catch { }
                }
                row["AttendanceText"] = attendanceText;
                row["NoticePregnancyDate"] = rec.NoticePregnancyDate?.ToString("dd-MM-yyyy") ?? "";
                row["NoticeDeliveryDate"] = rec.NoticeDeliveryDate?.ToString("dd-MM-yyyy") ?? "";
                row["ProofBirthDate"] = rec.ProofBirthDate?.ToString("dd-MM-yyyy") ?? "";
                row["ProofDeathDate"] = rec.ProofDeathDate?.ToString("dd-MM-yyyy") ?? "";
                row["AdvanceAmount"] = rec.AdvanceAmount?.ToString("0.00") ?? "";
                row["AdvanceDate"] = rec.AdvanceDate?.ToString("dd-MM-yyyy") ?? "";
                row["SubsequentAmount"] = rec.SubsequentAmount?.ToString("0.00") ?? "";
                row["SubsequentDate"] = rec.SubsequentDate?.ToString("dd-MM-yyyy") ?? "";
                row["BonusAmount"] = rec.BonusAmount?.ToString("0.00") ?? "";
                row["LeaveWagesSec9"] = rec.LeaveWagesSec9?.ToString("0.00") ?? "";
                row["LeaveWagesSec10"] = rec.LeaveWagesSec10?.ToString("0.00") ?? "";
                row["Remarks"] = rec.Remarks ?? "";

                dt.Rows.Add(row);
            }

            var reportPath = Path.Combine(Directory.GetCurrentDirectory(), "ReportTemplate", "Form_A.rdlc");
            using var localReport = new LocalReport();
            localReport.ReportPath = reportPath;
            localReport.DataSources.Add(new ReportDataSource("MustorDataSet", dt));

            return localReport.Render("PDF");
        }

        public byte[] GenerateMustorRollsExcel(List<MustorRollRecord> records, Organization org)
        {
            using (var workbook = new XLWorkbook())
            {
                var worksheet = workbook.Worksheets.Add("Mustor Roll");
                int currentRow = 1;
                string[] headers = {
                    "Sl No", "Woman Name", "Age", "Husband/Father Name", "Nature of Work", "Date of Employment",
                    "Attendance", "Notice Pregnancy", "Notice Delivery", "Proof Birth", "Proof Death",
                    "Advance Amt", "Advance Date", "Subsequent Amt", "Subsequent Date", "Bonus",
                    "Leave Wages Sec9", "Leave Wages Sec10", "Remarks"
                };

                for (int i = 0; i < headers.Length; i++) worksheet.Cell(currentRow, i + 1).Value = headers[i];

                var headerRange = worksheet.Range(1, 1, 1, headers.Length);
                headerRange.Style.Font.Bold = true;
                headerRange.Style.Fill.BackgroundColor = XLColor.LightGray;

                int serial = 1;
                foreach (var rec in records)
                {
                    currentRow++;
                    worksheet.Cell(currentRow, 1).Value = serial++;
                    worksheet.Cell(currentRow, 2).Value = rec.WomanName;
                    worksheet.Cell(currentRow, 3).Value = rec.Age?.ToString() ?? "";
                    worksheet.Cell(currentRow, 4).Value = rec.HusbandOrFatherName ?? "";
                    worksheet.Cell(currentRow, 5).Value = rec.NatureOfWork ?? "";
                    worksheet.Cell(currentRow, 6).Value = rec.DateOfEmployment?.ToString("dd-MM-yyyy") ?? "";
                    
                    var attendanceText = "";
                    if (!string.IsNullOrEmpty(rec.AttendanceJson))
                    {
                        try
                        {
                            var attList = JsonConvert.DeserializeObject<List<MustorAttendanceRow>>(rec.AttendanceJson);
                            if (attList != null)
                            {
                                foreach (var att in attList) attendanceText += $"{att.MonthYear}: E={att.DaysEmployed ?? 0}, L={att.DaysLaidOff ?? 0}, N={att.DaysNotEmployed ?? 0}\n";
                            }
                        }
                        catch { }
                    }
                    worksheet.Cell(currentRow, 7).Value = attendanceText;
                    worksheet.Cell(currentRow, 8).Value = rec.NoticePregnancyDate?.ToString("dd-MM-yyyy") ?? "";
                    worksheet.Cell(currentRow, 9).Value = rec.NoticeDeliveryDate?.ToString("dd-MM-yyyy") ?? "";
                    worksheet.Cell(currentRow, 10).Value = rec.ProofBirthDate?.ToString("dd-MM-yyyy") ?? "";
                    worksheet.Cell(currentRow, 11).Value = rec.ProofDeathDate?.ToString("dd-MM-yyyy") ?? "";
                    worksheet.Cell(currentRow, 12).Value = rec.AdvanceAmount?.ToString("0.00") ?? "";
                    worksheet.Cell(currentRow, 13).Value = rec.AdvanceDate?.ToString("dd-MM-yyyy") ?? "";
                    worksheet.Cell(currentRow, 14).Value = rec.SubsequentAmount?.ToString("0.00") ?? "";
                    worksheet.Cell(currentRow, 15).Value = rec.SubsequentDate?.ToString("dd-MM-yyyy") ?? "";
                    worksheet.Cell(currentRow, 16).Value = rec.BonusAmount?.ToString("0.00") ?? "";
                    worksheet.Cell(currentRow, 17).Value = rec.LeaveWagesSec9?.ToString("0.00") ?? "";
                    worksheet.Cell(currentRow, 18).Value = rec.LeaveWagesSec10?.ToString("0.00") ?? "";
                    worksheet.Cell(currentRow, 19).Value = rec.Remarks ?? "";
                }
                worksheet.Columns().AdjustToContents();
                using var stream = new MemoryStream();
                workbook.SaveAs(stream);
                return stream.ToArray();
            }
        }

        public byte[] GenerateDangerousOccurrencesPdf(List<DangerousOccurrence> records, Organization org)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var dt = new DataTable();
            dt.TableName = "DangerousOccurrenceDataSet";
            dt.Columns.Add("OrgName");
            dt.Columns.Add("OrgAddress");
            dt.Columns.Add("CalendarYear");
            dt.Columns.Add("SerialNo");
            dt.Columns.Add("OccurrenceDateTime");
            dt.Columns.Add("ReportDespatchDate");
            dt.Columns.Add("Place");
            dt.Columns.Add("Description");
            dt.Columns.Add("DamageDetails");
            dt.Columns.Add("Remarks");

            foreach (var rec in records)
            {
                var row = dt.NewRow();
                row["OrgName"] = org.Name;
                row["OrgAddress"] = org.Address ?? "";
                row["CalendarYear"] = rec.CalendarYear.ToString();
                if (rec.DangerousOccurrenceSerialNo == 0)
                {
                    row["SerialNo"] = "---------";
                    row["OccurrenceDateTime"] = "No Dangerous";
                    row["ReportDespatchDate"] = "Occurrences";
                    row["Place"] = "happened";
                    row["Description"] = "during the Year";
                    row["DamageDetails"] = rec.CalendarYear.ToString();
                    row["Remarks"] = "---------";
                }
                else
                {
                    row["SerialNo"] = rec.DangerousOccurrenceSerialNo.ToString();
                    row["OccurrenceDateTime"] = rec.OccurrenceDatetime?.ToString("dd-MM-yyyy HH:mm") ?? "---------";
                    row["ReportDespatchDate"] = rec.Form18aDespatchDate?.ToString("dd-MM-yyyy") ?? "---------";
                    row["Place"] = rec.DangerousOccurrencePlace ?? "---------";
                    row["Description"] = rec.OccurrenceDescriptionActionTaken ?? "---------";
                    row["DamageDetails"] = rec.DamageDetailsDamageLossRepairReplacementCost ?? "---------";
                    row["Remarks"] = rec.ManagerRemarksAndInitials ?? "---------";
                }
                dt.Rows.Add(row);
            }

            var reportPath = Path.Combine(Directory.GetCurrentDirectory(), "ReportTemplate", "Form_26_A.rdlc");
            using var localReport = new LocalReport();
            localReport.ReportPath = reportPath;
            localReport.DataSources.Add(new ReportDataSource("DangerousOccurrenceDataSet", dt));
            return localReport.Render("PDF");
        }

        public byte[] GenerateDangerousOccurrencesExcel(List<DangerousOccurrence> records, Organization org)
        {
            using (var workbook = new XLWorkbook())
            {
                var worksheet = workbook.Worksheets.Add("Dangerous Occurrences");
                var currentRow = 1;
                worksheet.Cell(currentRow, 1).Value = "Sl. No.";
                worksheet.Cell(currentRow, 2).Value = "Calendar Year";
                worksheet.Cell(currentRow, 3).Value = "Date & Hour of Occurrence";
                worksheet.Cell(currentRow, 4).Value = "Date of Despatch of Report";
                worksheet.Cell(currentRow, 5).Value = "Place of Occurrence";
                worksheet.Cell(currentRow, 6).Value = "Nature of Occurrence & Action Taken";
                worksheet.Cell(currentRow, 7).Value = "Details of Damage/Repair Cost";
                worksheet.Cell(currentRow, 8).Value = "Manager's Remarks";

                var headerRange = worksheet.Range(currentRow, 1, currentRow, 8);
                headerRange.Style.Font.Bold = true;
                headerRange.Style.Fill.BackgroundColor = XLColor.LightGray;
                headerRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                headerRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;

                foreach (var rec in records)
                {
                    currentRow++;
                    if (rec.DangerousOccurrenceSerialNo == 0)
                    {
                        worksheet.Cell(currentRow, 1).Value = "---------";
                        worksheet.Cell(currentRow, 2).Value = rec.CalendarYear;
                        worksheet.Cell(currentRow, 3).Value = rec.DangerousOccurrencePlace ?? "No Dangerous Occurrences";
                        worksheet.Range(currentRow, 3, currentRow, 8).Merge().Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    }
                    else
                    {
                        worksheet.Cell(currentRow, 1).Value = rec.DangerousOccurrenceSerialNo;
                        worksheet.Cell(currentRow, 2).Value = rec.CalendarYear;
                        worksheet.Cell(currentRow, 3).Value = rec.OccurrenceDatetime?.ToString("dd-MM-yyyy HH:mm") ?? "---------";
                        worksheet.Cell(currentRow, 4).Value = rec.Form18aDespatchDate?.ToString("dd-MM-yyyy") ?? "---------";
                        worksheet.Cell(currentRow, 5).Value = rec.DangerousOccurrencePlace ?? "---------";
                        worksheet.Cell(currentRow, 6).Value = rec.OccurrenceDescriptionActionTaken ?? "---------";
                        worksheet.Cell(currentRow, 7).Value = rec.DamageDetailsDamageLossRepairReplacementCost ?? "---------";
                        worksheet.Cell(currentRow, 8).Value = rec.ManagerRemarksAndInitials ?? "---------";
                    }
                    worksheet.Range(currentRow, 1, currentRow, 8).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                    worksheet.Range(currentRow, 1, currentRow, 8).Style.Border.InsideBorder = XLBorderStyleValues.Thin;
                }
                worksheet.Columns().AdjustToContents();
                using var stream = new MemoryStream();
                workbook.SaveAs(stream);
                return stream.ToArray();
            }
        }
    public byte[] GenerateAttendanceRegisterPdf(List<Employee> employees, List<EmpAttendanceRecord> attendanceRecords, Organization org, int month, int year)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        var dt = new DataTable();
        dt.TableName = "AttendanceDataSet";
        dt.Columns.Add("OrgName");
        dt.Columns.Add("OrgAddress");
        dt.Columns.Add("MonthYear");
        dt.Columns.Add("SlNo");
        dt.Columns.Add("EmpName");
        dt.Columns.Add("EmpCode");
        dt.Columns.Add("Designation");
        dt.Columns.Add("DayNo");
        dt.Columns.Add("FN");
        dt.Columns.Add("AN");
        dt.Columns.Add("TotalPresent", typeof(double));
        dt.Columns.Add("TotalPaidLeave", typeof(double));
        dt.Columns.Add("TotalPay", typeof(double));

        var monthName = new DateTime(year, month, 1).ToString("MMMM yyyy");
        int daysInMonth = DateTime.DaysInMonth(year, month);
        var attendanceMap = attendanceRecords.GroupBy(r => r.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());
        int serial = 1;

        using var conn = _db.CreateConnection();
        var policy = conn.QueryFirstOrDefault<OrganizationWeekendPolicy>(
            "sp_GetOrganizationWeekendPolicy",
            new { OrganizationId = org.Id },
            commandType: CommandType.StoredProcedure
        );

        foreach (var emp in employees)
        {
            attendanceMap.TryGetValue(emp.Id, out var empAtt);
            double totalPresent = 0;
            double totalPaidLeave = 0;

            // Step 1: Pre-calculate totals (each half = 0.5)
            for (int d = 1; d <= daysInMonth; d++)
            {
                var date = new DateTime(year, month, d);
                
                // Pro-rating: Skip if outside employment window
                if (date < emp.JoiningDate || (emp.DateOfExit != null && date > emp.DateOfExit))
                    continue;

                var record = empAtt?.FirstOrDefault(r => r.Date.Date == date.Date);
                
                string fn = record?.FN;
                string an = record?.AN;

                // Weekend logic if unmarked
                if (record == null)
                {
                    int dayOfWeek = (int)date.DayOfWeek; // 0=Sun, 6=Sat
                    int weekNum = (date.Day + 6) / 7;
                    bool isWeekend = false;

                    if (dayOfWeek == 0 && ((int)Math.Pow(2, weekNum - 1) & (policy?.SunWeekMask ?? 31)) > 0) isWeekend = true;
                    if (dayOfWeek == 6 && ((int)Math.Pow(2, weekNum - 1) & (policy?.SatWeekMask ?? 0)) > 0) isWeekend = true;

                    if (isWeekend) { fn = "WK"; an = "WK"; }
                }

                // Function to increment correct counter
                Action<string> countStatus = (status) => {
                    if (string.IsNullOrWhiteSpace(status)) return;
                    switch (status.ToUpper()) {
                        case "P": totalPresent += 0.5; break;
                        case "WK":
                        case "CL":
                        case "H": totalPaidLeave += 0.5; break;
                    }
                };
                countStatus(fn ?? "");
                countStatus(an ?? "");
            }

            // Step 2: Add rows for each day
            for (int d = 1; d <= daysInMonth; d++)
            {
                var date = new DateTime(year, month, d);
                var record = empAtt?.FirstOrDefault(r => r.Date.Date == date.Date);
                var row = dt.NewRow();
                row["OrgName"] = org.Name;
                row["OrgAddress"] = org.Address ?? "";
                row["MonthYear"] = monthName.ToUpper();
                row["SlNo"] = serial.ToString();
                row["EmpName"] = emp.Name;
                row["EmpCode"] = emp.EmployeeCode ?? "--";
                row["Designation"] = emp.Designation ?? "--";
                row["DayNo"] = d.ToString("00");
                
                string fn = record?.FN;
                string an = record?.AN;

                // Apply Weekend Logic if unmarked AND within employment window
                if (record == null && date >= emp.JoiningDate && (emp.DateOfExit == null || date <= emp.DateOfExit))
                {
                    int dayOfWeek = (int)date.DayOfWeek;
                    int weekNum = (date.Day + 6) / 7;
                    bool isWeekend = false;
                    if (dayOfWeek == 0 && ((int)Math.Pow(2, weekNum - 1) & (policy?.SunWeekMask ?? 31)) > 0) isWeekend = true;
                    if (dayOfWeek == 6 && ((int)Math.Pow(2, weekNum - 1) & (policy?.SatWeekMask ?? 0)) > 0) isWeekend = true;
                    
                    if (isWeekend) { fn = "WK"; an = "WK"; }
                }

                row["FN"] = string.IsNullOrWhiteSpace(fn) ? "-" : fn;
                row["AN"] = string.IsNullOrWhiteSpace(an) ? "-" : an;
                
                row["TotalPresent"] = totalPresent;
                row["TotalPaidLeave"] = totalPaidLeave;
                row["TotalPay"] = totalPresent + totalPaidLeave;
                dt.Rows.Add(row);
            }
            serial++;
        }

        using var localReport = new LocalReport();
        var reportPath = Path.Combine(Directory.GetCurrentDirectory(), "ReportTemplate", "Attendance_Register.rdlc");
        localReport.ReportPath = reportPath;
        localReport.DataSources.Add(new ReportDataSource("AttendanceDataSet", dt));

        return localReport.Render("PDF");
    }

    public byte[] GenerateAttendanceRegisterExcel(List<Employee> employees, List<EmpAttendanceRecord> attendanceRecords, Organization org, int month, int year)
    {
        using (var workbook = new XLWorkbook())
        {
            var monthDateTime = new DateTime(year, month, 1);
            var monthName = monthDateTime.ToString("MMMM");
            var worksheet = workbook.Worksheets.Add("Attendance Register");
            int daysInMonth = DateTime.DaysInMonth(year, month);
            int currentRow = 1;

            // Support Provider
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

            // 1. Title Rows (spanning approx 70 columns now)
            int totalCols = 3 + (daysInMonth * 2) + 3; // SlNo + Name + Code + Days*2 + Metrics(3)
            
            worksheet.Cell(currentRow, 1).Value = "FORM XXV: REGISTER OF ATTENDANCE / MUSTER ROLL";
            worksheet.Range(currentRow, 1, currentRow, totalCols).Merge().Style.Font.Bold = true;
            worksheet.Range(currentRow, 1, currentRow, totalCols).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            worksheet.Range(currentRow, 1, currentRow, totalCols).Style.Font.FontSize = 14;
            currentRow++;

            worksheet.Cell(currentRow, 1).Value = $"{org.Name} - {org.Address}";
            worksheet.Range(currentRow, 1, currentRow, totalCols).Merge().Style.Font.Bold = true;
            worksheet.Range(currentRow, 1, currentRow, totalCols).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            currentRow++;

            worksheet.Cell(currentRow, 1).Value = $"Attendance Register for the Month of {monthName.ToUpper()} {year}";
            worksheet.Range(currentRow, 1, currentRow, totalCols).Merge().Style.Font.Bold = true;
            worksheet.Range(currentRow, 1, currentRow, totalCols).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            currentRow += 2;

            // 2. Double-Level Headers
            // Row A: Static headers and Day Numbers
            worksheet.Cell(currentRow, 1).Value = "Sl.No";
            worksheet.Range(currentRow, 1, currentRow + 1, 1).Merge();
            worksheet.Cell(currentRow, 2).Value = "Employee Name";
            worksheet.Range(currentRow, 2, currentRow + 1, 2).Merge();
            worksheet.Cell(currentRow, 3).Value = "Emp Code";
            worksheet.Range(currentRow, 3, currentRow + 1, 3).Merge();

            for (int d = 1; d <= daysInMonth; d++)
            {
                int startCol = 4 + ((d - 1) * 2);
                worksheet.Cell(currentRow, startCol).Value = d.ToString("00");
                worksheet.Range(currentRow, startCol, currentRow, startCol + 1).Merge();
                
                // Row B: FH/SH
                worksheet.Cell(currentRow + 1, startCol).Value = "FH";
                worksheet.Cell(currentRow + 1, startCol + 1).Value = "SH";
            }

            int metricStart = 4 + (daysInMonth * 2);
            worksheet.Cell(currentRow, metricStart).Value = "Total P";
            worksheet.Range(currentRow, metricStart, currentRow + 1, metricStart).Merge();
            worksheet.Cell(currentRow, metricStart + 1).Value = "Paid Leave";
            worksheet.Range(currentRow, metricStart + 1, currentRow + 1, metricStart + 1).Merge();
            worksheet.Cell(currentRow, metricStart + 2).Value = "TOTAL PAY";
            worksheet.Range(currentRow, metricStart + 2, currentRow + 1, metricStart + 2).Merge();

            var headerRange = worksheet.Range(currentRow, 1, currentRow + 1, totalCols);
            headerRange.Style.Font.Bold = true;
            headerRange.Style.Fill.BackgroundColor = XLColor.LightGray;
            headerRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            headerRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            headerRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            headerRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
            currentRow += 2;

            // 3. Data Rows
            int serial = 1;
            var attendanceMap = attendanceRecords.GroupBy(r => r.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());
            int dataStartRow = currentRow;

            using var conn = _db.CreateConnection();
            var policy = conn.QueryFirstOrDefault<OrganizationWeekendPolicy>(
                "sp_GetOrganizationWeekendPolicy",
                new { OrganizationId = org.Id },
                commandType: CommandType.StoredProcedure
            );

            foreach (var emp in employees)
            {
                worksheet.Cell(currentRow, 1).Value = serial++;
                worksheet.Cell(currentRow, 2).Value = emp.Name;
                worksheet.Cell(currentRow, 3).Value = emp.EmployeeCode ?? "--";

                double totalPresent = 0;
                double totalPaidLeave = 0;
                attendanceMap.TryGetValue(emp.Id, out var empAtt);

                for (int d = 1; d <= daysInMonth; d++)
                {
                    int startCol = 4 + ((d - 1) * 2);
                    var date = new DateTime(year, month, d);
                    var record = empAtt?.FirstOrDefault(r => r.Date.Date == date.Date);
                    
                    string fn = record?.FN;
                    string sh = record?.AN;

                    // 1. Employment Window Check (Pro-rating)
                    bool isEmployed = date >= emp.JoiningDate && (emp.DateOfExit == null || date <= emp.DateOfExit);

                    // 2. Weekend logic if unmarked AND employed
                    if (record == null && isEmployed)
                    {
                        int dayOfWeek = (int)date.DayOfWeek;
                        int weekNum = (date.Day + 6) / 7;
                        bool isWeekend = false;
                        if (dayOfWeek == 0 && ((int)Math.Pow(2, weekNum - 1) & (policy?.SunWeekMask ?? 31)) > 0) isWeekend = true;
                        if (dayOfWeek == 6 && ((int)Math.Pow(2, weekNum - 1) & (policy?.SatWeekMask ?? 0)) > 0) isWeekend = true;

                        if (isWeekend) { fn = "WK"; sh = "WK"; }
                    }

                    // If future date OR not employed, leave blank
                    if (date.Date > DateTime.Today || !isEmployed) { fn = ""; sh = ""; }

                    worksheet.Cell(currentRow, startCol).Value = string.IsNullOrWhiteSpace(fn) ? "-" : fn;
                    worksheet.Cell(currentRow, startCol + 1).Value = string.IsNullOrWhiteSpace(sh) ? "-" : sh;

                    // Calculation logic (Holiday 'H' = Paid Leave)
                    Action<string> process = (s) => {
                        if (s == "P") totalPresent += 0.5;
                        else if (s == "WK" || s == "CL" || s == "H") totalPaidLeave += 0.5;
                    };
                    process(fn ?? "");
                    process(sh ?? "");
                }

                worksheet.Cell(currentRow, metricStart).Value = totalPresent;
                worksheet.Cell(currentRow, metricStart + 1).Value = totalPaidLeave;
                worksheet.Cell(currentRow, metricStart + 2).Value = totalPresent + totalPaidLeave;
                
                // Borders
                worksheet.Range(currentRow, 1, currentRow, totalCols).Style.Border.InsideBorder = XLBorderStyleValues.Thin;
                worksheet.Range(currentRow, 1, currentRow, totalCols).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                worksheet.Range(currentRow, 4, currentRow, totalCols).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                currentRow++;
            }

            // 4. Vertical Footer Totals (TOTAL (P))
            worksheet.Cell(currentRow, 2).Value = "TOTAL (P)";
            worksheet.Cell(currentRow, 2).Style.Font.Bold = true;
            worksheet.Cell(currentRow, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            // Total P for every FH/SH column
            for (int c = 4; c < metricStart; c++)
            {
                double colP = 0;
                for (int r = dataStartRow; r < currentRow; r++)
                {
                    var val = worksheet.Cell(r, c).Value.ToString();
                    if (val == "P") colP += 0.5;
                }
                worksheet.Cell(currentRow, c).Value = colP;
                worksheet.Cell(currentRow, c).Style.Font.Bold = true;
                worksheet.Cell(currentRow, c).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            }

            // Vertical sums for the metrics (Total P, Paid Leave, TOTAL PAY)
            for (int m = 0; m < 3; m++)
            {
                double colSum = 0;
                for (int r = dataStartRow; r < currentRow; r++)
                {
                    var cellVal = worksheet.Cell(r, metricStart + m).Value;
                    if (cellVal.IsNumber) colSum += cellVal.GetNumber();
                }
                worksheet.Cell(currentRow, metricStart + m).Value = colSum;
                worksheet.Cell(currentRow, metricStart + m).Style.Font.Bold = true;
                worksheet.Cell(currentRow, metricStart + m).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            }

            // Styling the footer row
            var footerRange = worksheet.Range(currentRow, 1, currentRow, totalCols);
            footerRange.Style.Fill.BackgroundColor = XLColor.LightGray;
            footerRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            footerRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
            currentRow++;

            // 5. Legend row at bottom
            currentRow++;
            worksheet.Cell(currentRow, 1).Value = "Legend: P - Present, A - Absent, CL - Casual Leave, WK - Week Off, H - Holiday, CS - Compensatory Leave, OD - On Duty";
            worksheet.Range(currentRow, 1, currentRow, 20).Merge().Style.Font.FontSize = 9;
            worksheet.Range(currentRow, 1, currentRow, 20).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
            worksheet.Range(currentRow, 1, currentRow, 20).Style.Font.Italic = true;

            worksheet.Columns().AdjustToContents();
            
            using (var stream = new MemoryStream())
            {
                workbook.SaveAs(stream);
                return stream.ToArray();
            }
        }
        }
        public byte[] GenerateStaffSalaryExcel(List<StaffSalary> records, Organization org, int month, int year)
        {
            using (var workbook = new XLWorkbook())
            {
                var monthName = new DateTime(year, month, 1).ToString("MMMM");
                var worksheet = workbook.Worksheets.Add($"Payroll_{monthName}_{year}");
                int currentRow = 1;

                // Title
                worksheet.Cell(currentRow, 1).Value = org.Name;
                worksheet.Range(currentRow, 1, currentRow, 10).Merge().Style.Font.Bold = true;
                worksheet.Range(currentRow, 1, currentRow, 10).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                currentRow++;

                worksheet.Cell(currentRow, 1).Value = $"Monthly Salary Register - {monthName} {year}";
                worksheet.Range(currentRow, 1, currentRow, 10).Merge().Style.Font.Bold = true;
                worksheet.Range(currentRow, 1, currentRow, 10).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                currentRow += 2;

                // Identify ALL unique allowance and deduction names
                var allowanceNames = new HashSet<string>();
                var manualDeductionNames = new HashSet<string>();
                bool hasPF = false;
                bool hasESI = false;

                foreach (var r in records)
                {
                    if (!string.IsNullOrEmpty(r.AllowancesDetail))
                    {
                        var list = JsonConvert.DeserializeObject<List<dynamic>>(r.AllowancesDetail);
                        if (list != null) {
                            foreach (var item in list) {
                                string? name = (string?)item.name;
                                if (!string.IsNullOrEmpty(name)) allowanceNames.Add(name);
                            }
                        }
                    }
                    if (!string.IsNullOrEmpty(r.DeductionsDetail))
                    {
                        var list = JsonConvert.DeserializeObject<List<dynamic>>(r.DeductionsDetail);
                        if (list != null) {
                            foreach (var item in list) {
                                string? name = (string?)item.name;
                                if (string.IsNullOrEmpty(name)) continue;
                                
                                if (name == "PF") hasPF = true;
                                else if (name == "ESI") hasESI = true;
                                else manualDeductionNames.Add(name);
                            }
                        }
                    }
                }

                var sortedAllowances = allowanceNames.OrderBy(n => n).ToList();
                var sortedManualDeductions = manualDeductionNames.OrderBy(n => n).ToList();

                // Build Headers
                var groupRow = currentRow;
                var subHeaderRow = currentRow + 1;

                int col = 1;
                // Core Details Group
                worksheet.Cell(groupRow, col).Value = "Core Details";
                worksheet.Range(groupRow, col, groupRow, col + 7).Merge();
                
                worksheet.Cell(subHeaderRow, col++).Value = "Sl. No.";
                worksheet.Cell(subHeaderRow, col++).Value = "Employee Name";
                worksheet.Cell(subHeaderRow, col++).Value = "Staff ID";
                worksheet.Cell(subHeaderRow, col++).Value = "Base Basic Pay";
                worksheet.Cell(subHeaderRow, col++).Value = "Present Days";
                worksheet.Cell(subHeaderRow, col++).Value = "Total Days";
                worksheet.Cell(subHeaderRow, col++).Value = "LOP";
                worksheet.Cell(subHeaderRow, col++).Value = "Earned Basic Pay";

                // Allowances Group
                int allowanceColCount = (sortedAllowances.Count * 2);
                if (allowanceColCount > 0)
                {
                    worksheet.Cell(groupRow, col).Value = "Allowances (Earnings)";
                    worksheet.Range(groupRow, col, groupRow, col + allowanceColCount - 1).Merge();
                    foreach (var name in sortedAllowances) 
                    {
                        worksheet.Cell(subHeaderRow, col++).Value = $"{name} (Full)";
                        worksheet.Cell(subHeaderRow, col++).Value = $"{name} (Earned)";
                    }
                }
                else
                {
                    worksheet.Cell(groupRow, col).Value = "Allowances";
                    col++;
                }

                // Statutory Deductions Group
                int statDedColCount = (hasPF ? 1 : 0) + (hasESI ? 1 : 0) + 1; // Always show PT if calculated
                if (statDedColCount > 0)
                {
                    worksheet.Cell(groupRow, col).Value = "Deductions (Statutory)";
                    worksheet.Range(groupRow, col, groupRow, col + statDedColCount - 1).Merge();
                    if (hasPF) worksheet.Cell(subHeaderRow, col++).Value = "PF";
                    if (hasESI) worksheet.Cell(subHeaderRow, col++).Value = "ESI";
                    worksheet.Cell(subHeaderRow, col++).Value = "PT";
                }

                // Employer Share Group
                worksheet.Cell(groupRow, col).Value = "Employer Share / Tracking";
                worksheet.Range(groupRow, col, groupRow, col + 7).Merge();
                
                worksheet.Cell(subHeaderRow, col++).Value = "PF Wage";
                worksheet.Cell(subHeaderRow, col++).Value = "ESI Gross";
                worksheet.Cell(subHeaderRow, col++).Value = "EPS (8.33%)";
                worksheet.Cell(subHeaderRow, col++).Value = "ER (3.67%)";
                worksheet.Cell(subHeaderRow, col++).Value = "EDLI (0.5%)";
                worksheet.Cell(subHeaderRow, col++).Value = "Admin (0.5%)";
                worksheet.Cell(subHeaderRow, col++).Value = "ESIC ER (3.25%)";
                worksheet.Cell(subHeaderRow, col++).Value = "Total Emp. PF";

                // Manual Deductions Group
                int manualDedCount = sortedManualDeductions.Count * 2;
                if (manualDedCount > 0)
                {
                    worksheet.Cell(groupRow, col).Value = "Manual Deductions";
                    worksheet.Range(groupRow, col, groupRow, col + manualDedCount - 1).Merge();
                    foreach (var name in sortedManualDeductions) 
                    {
                        worksheet.Cell(subHeaderRow, col++).Value = $"{name} (Full)";
                        worksheet.Cell(subHeaderRow, col++).Value = $"{name} (Earned)";
                    }
                }

                // Final Summary Group
                worksheet.Cell(groupRow, col).Value = "Financial Summary";
                worksheet.Range(groupRow, col, groupRow, col + 2).Merge();
                worksheet.Cell(subHeaderRow, col++).Value = "Total Allowances";
                worksheet.Cell(subHeaderRow, col++).Value = "Total Deductions";
                worksheet.Cell(subHeaderRow, col++).Value = "Net Payout";

                var headerRange = worksheet.Range(groupRow, 1, subHeaderRow, col - 1);
                headerRange.Style.Font.Bold = true;
                headerRange.Style.Fill.BackgroundColor = XLColor.LightGray;
                headerRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                headerRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                headerRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
                currentRow += 2;

                // Data Rows
                int serial = 1;
                var sortedRecords = records.OrderBy(r => r.EmployeeName).ToList();
                foreach (var r in sortedRecords)
                {
                    int currentCol = 1;
                    worksheet.Cell(currentRow, currentCol++).Value = serial++;
                    worksheet.Cell(currentRow, currentCol++).Value = r.EmployeeName;
                    worksheet.Cell(currentRow, currentCol++).Value = r.EmployeeCode;
                    worksheet.Cell(currentRow, currentCol++).Value = r.BaseBasicPay;
                    worksheet.Cell(currentRow, currentCol++).Value = (double)r.PresentDays;
                    worksheet.Cell(currentRow, currentCol++).Value = r.TotalDaysInMonth;
                    worksheet.Cell(currentRow, currentCol++).Value = r.TotalDaysInMonth > 0 ? (double)(r.TotalDaysInMonth - r.PresentDays) : 0;
                    worksheet.Cell(currentRow, currentCol++).Value = r.NetSalary;

                    // Allowances Logic
                    var allowanceMap = new Dictionary<string, (decimal Full, decimal Earned)>();
                    if (!string.IsNullOrEmpty(r.AllowancesDetail))
                    {
                        var list = JsonConvert.DeserializeObject<List<dynamic>>(r.AllowancesDetail);
                        if (list != null)
                        {
                            foreach (var item in list)
                            {
                                string? n = (string?)item.name;
                                if (string.IsNullOrEmpty(n)) continue;
                                decimal earned = (decimal?)(item.amount) ?? 0m;
                                decimal full = (decimal?)(item.baseAmount) ?? earned;
                                if (item.baseAmount == null && r.PresentDays > 0 && r.TotalDaysInMonth > 0)
                                    full = Math.Round(earned * r.TotalDaysInMonth / r.PresentDays, 2);
                                allowanceMap[n] = (full, earned);
                            }
                        }
                    }
                    foreach (var name in sortedAllowances)
                    {
                        if (allowanceMap.TryGetValue(name, out var vals))
                        {
                            worksheet.Cell(currentRow, currentCol++).Value = vals.Full;
                            worksheet.Cell(currentRow, currentCol++).Value = vals.Earned;
                        }
                        else { worksheet.Cell(currentRow, currentCol++).Value = 0; worksheet.Cell(currentRow, currentCol++).Value = 0; }
                    }

                    // Deductions Logic (Statutory + Manual)
                    var deductionMap = new Dictionary<string, (decimal Full, decimal Earned)>();
                    if (!string.IsNullOrEmpty(r.DeductionsDetail))
                    {
                        var list = JsonConvert.DeserializeObject<List<dynamic>>(r.DeductionsDetail);
                        if (list != null)
                        {
                            foreach (var item in list)
                            {
                                string? n = (string?)item.name;
                                if (string.IsNullOrEmpty(n)) continue;
                                decimal earned = (decimal?)(item.amount) ?? 0m;
                                decimal full = (decimal?)(item.baseAmount) ?? earned;
                                if (item.baseAmount == null && r.PresentDays > 0 && r.TotalDaysInMonth > 0 && (n != "PF" && n != "ESI"))
                                    full = Math.Round(earned * r.TotalDaysInMonth / r.PresentDays, 2);
                                deductionMap[n] = (full, earned);
                            }
                        }
                    }

                    // PF / ESI / PT Columns
                    if (hasPF) worksheet.Cell(currentRow, currentCol++).Value = deductionMap.TryGetValue("PF", out var pfVals) ? pfVals.Earned : 0;
                    if (hasESI) worksheet.Cell(currentRow, currentCol++).Value = deductionMap.TryGetValue("ESI", out var esiVals) ? esiVals.Earned : 0;
                    worksheet.Cell(currentRow, currentCol++).Value = deductionMap.TryGetValue("Professional Tax", out var ptVals) ? ptVals.Earned : 0;

                    // Employer Tracking
                    worksheet.Cell(currentRow, currentCol++).Value = r.PFWage;
                    worksheet.Cell(currentRow, currentCol++).Value = r.ESIGross;
                    worksheet.Cell(currentRow, currentCol++).Value = r.EPSAmount;
                    worksheet.Cell(currentRow, currentCol++).Value = r.PFERAmount;
                    worksheet.Cell(currentRow, currentCol++).Value = r.EDLIAmount;
                    worksheet.Cell(currentRow, currentCol++).Value = r.PFAdminAmount;
                    worksheet.Cell(currentRow, currentCol++).Value = r.ESIERAmount;
                    worksheet.Cell(currentRow, currentCol++).Value = r.EPFERShare;

                    // Manual Deductions (Full & Earned)
                    foreach (var name in sortedManualDeductions)
                    {
                        if (deductionMap.TryGetValue(name, out var vals))
                        {
                            worksheet.Cell(currentRow, currentCol++).Value = vals.Full;
                            worksheet.Cell(currentRow, currentCol++).Value = vals.Earned;
                        }
                        else { worksheet.Cell(currentRow, currentCol++).Value = 0; worksheet.Cell(currentRow, currentCol++).Value = 0; }
                    }

                    worksheet.Cell(currentRow, currentCol++).Value = r.TotalAllowance;
                    worksheet.Cell(currentRow, currentCol++).Value = r.TotalDeduction;
                    worksheet.Cell(currentRow, currentCol++).Value = r.NetPay;
                    
                    currentRow++;
                }

                worksheet.Columns().AdjustToContents();
                worksheet.Range(currentRow - serial + 1, 1, currentRow - 1, col - 1).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                worksheet.Range(currentRow - serial + 1, 1, currentRow - 1, col - 1).Style.Border.InsideBorder = XLBorderStyleValues.Thin;

                using (var stream = new MemoryStream())
                {
                    workbook.SaveAs(stream);
                    return stream.ToArray();
                }
            }
        }
        public byte[] GenerateStaffSalaryPdf(List<StaffSalary> records, Organization org, int month, int year)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

            var dt = new DataTable();
            dt.TableName = "SalaryDataSet";
            dt.Columns.Add("OrgName");
            dt.Columns.Add("OrgAddress");
            dt.Columns.Add("MonthYear");
            dt.Columns.Add("SlNo");
            dt.Columns.Add("EmpName");
            dt.Columns.Add("EmpCode");
            dt.Columns.Add("BaseBasicPay", typeof(decimal));
            dt.Columns.Add("PresentDays", typeof(decimal));
            dt.Columns.Add("TotalDays", typeof(int));
            dt.Columns.Add("LOPDays", typeof(decimal));
            dt.Columns.Add("EarnedBasic", typeof(decimal));
            dt.Columns.Add("TotalBaseAllowances", typeof(decimal));
            dt.Columns.Add("PF", typeof(decimal));
            dt.Columns.Add("ESI", typeof(decimal));
            dt.Columns.Add("PT", typeof(decimal));
            // Statutory details
            dt.Columns.Add("PFWage", typeof(decimal));
            dt.Columns.Add("ESIGross", typeof(decimal));
            dt.Columns.Add("EPS", typeof(decimal));
            dt.Columns.Add("ER_PF", typeof(decimal));
            dt.Columns.Add("EDLI", typeof(decimal));
            dt.Columns.Add("Admin", typeof(decimal));
            dt.Columns.Add("ESI_ER", typeof(decimal));
            dt.Columns.Add("EPF_ER_Share", typeof(decimal));
            
            // Financial Summary (Moved to the end)
            dt.Columns.Add("TotalAllowances", typeof(decimal));
            dt.Columns.Add("TotalDeductions", typeof(decimal));
            dt.Columns.Add("NetSalary", typeof(decimal));

            var monthName = new DateTime(year, month, 1).ToString("MMMM yyyy");
            int serial = 1;

            var sortedRecords = records.OrderBy(r => r.EmployeeName).ToList();
            foreach (var r in sortedRecords)
            {
                var row = dt.NewRow();
                row["OrgName"] = org.Name;
                row["OrgAddress"] = org.Address ?? "";
                row["MonthYear"] = monthName.ToUpper();
                row["SlNo"] = serial++.ToString();
                row["EmpName"] = r.EmployeeName;
                row["EmpCode"] = r.EmployeeCode ?? "--";
                row["BaseBasicPay"] = r.BaseBasicPay;
                row["PresentDays"] = r.PresentDays;
                row["TotalDays"] = r.TotalDaysInMonth;
                row["LOPDays"] = r.TotalDaysInMonth > 0 ? (decimal)(r.TotalDaysInMonth - r.PresentDays) : 0m;
                row["EarnedBasic"] = r.NetSalary; // NetSalary in model is Earned Basic
                row["TotalBaseAllowances"] = r.TotalBaseAllowance;
                
                // Extract PF and ESI from JSON
                var deductions = !string.IsNullOrEmpty(r.DeductionsDetail) 
                    ? JsonConvert.DeserializeObject<List<dynamic>>(r.DeductionsDetail) 
                    : null;
                
                decimal pf = 0, esi = 0, pt = 0;
                if (deductions != null)
                {
                    foreach (var d in deductions)
                    {
                        string name = (string)d.name;
                        if (name == "PF") pf = (decimal?)d.amount ?? 0;
                        else if (name == "ESI") esi = (decimal?)d.amount ?? 0;
                        else if (name == "Professional Tax") pt = (decimal?)d.amount ?? 0;
                    }
                }
                
                row["PF"] = pf;
                row["ESI"] = esi;
                row["PT"] = pt;

                row["PFWage"] = r.PFWage;
                row["ESIGross"] = r.ESIGross;
                row["EPS"] = r.EPSAmount;
                row["ER_PF"] = r.PFERAmount;
                row["EDLI"] = r.EDLIAmount;
                row["Admin"] = r.PFAdminAmount;
                row["ESI_ER"] = r.ESIERAmount;
                row["EPF_ER_Share"] = r.EPFERShare;

                row["TotalAllowances"] = r.TotalAllowance;
                row["TotalDeductions"] = r.TotalDeduction;
                row["NetSalary"] = r.NetPay;

                dt.Rows.Add(row);
            }

            var reportPath = Path.Combine(Directory.GetCurrentDirectory(), "ReportTemplate", "Salary_Register.rdlc");
            if (!File.Exists(reportPath))
            {
                throw new FileNotFoundException("Salary PDF template not found.");
            }

            using var localReport = new LocalReport();
            localReport.ReportPath = reportPath;
            localReport.DataSources.Add(new ReportDataSource("SalaryDataSet", dt));
            return localReport.Render("PDF");
        }

        public byte[] GenerateIndividualPaySlipPdf(StaffSalary salary, Employee employee, Organization org, int month, int year)
        {
            if (salary == null) throw new ArgumentNullException(nameof(salary), "StaffSalary is null");
            if (employee == null) throw new ArgumentNullException(nameof(employee), "Employee is null");
            if (org == null) throw new ArgumentNullException(nameof(org), "Organization is null");
            
            // Log for debugging
            Console.WriteLine($"[ExportService] Generating PaySlip for {employee.Name} ({employee.EmployeeCode}), Month: {month}, Year: {year}");

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

            var dt = new DataTable();
            dt.TableName = "PaySlipDataSet";
            dt.Columns.Add("OrgName");
            dt.Columns.Add("OrgAddress");
            dt.Columns.Add("MonthYear");
            dt.Columns.Add("EmpName");
            dt.Columns.Add("EmpCode");
            dt.Columns.Add("Designation");
            dt.Columns.Add("Department");
            dt.Columns.Add("Doj");
            dt.Columns.Add("BankName");
            dt.Columns.Add("AccNo");
            dt.Columns.Add("Ifsc");
            dt.Columns.Add("PfNo");
            dt.Columns.Add("EsiNo");
            dt.Columns.Add("LogoPath");
            dt.Columns.Add("TotalDays", typeof(int));
            dt.Columns.Add("PresentDays", typeof(decimal));
            dt.Columns.Add("LOPDays", typeof(decimal));
            dt.Columns.Add("BasicPay", typeof(decimal));
            dt.Columns.Add("EarnedBasic", typeof(decimal));
            dt.Columns.Add("GrossEarnings", typeof(decimal));
            dt.Columns.Add("FullGrossEarnings", typeof(decimal));
            dt.Columns.Add("GrossDeduction", typeof(decimal));
            dt.Columns.Add("NetSalary", typeof(decimal));
            dt.Columns.Add("EarningsList");
            dt.Columns.Add("DeductionsList");
            dt.Columns.Add("EarnParticulars");
            dt.Columns.Add("EarnFull");
            dt.Columns.Add("EarnActual");
            dt.Columns.Add("DedParticulars");
            dt.Columns.Add("DedAmount");
            
            // New Statutory fields
            dt.Columns.Add("PFWage", typeof(decimal));
            dt.Columns.Add("ESIGross", typeof(decimal));
            dt.Columns.Add("EPS", typeof(decimal));
            dt.Columns.Add("ER_PF", typeof(decimal));
            dt.Columns.Add("EDLI", typeof(decimal));
            dt.Columns.Add("Admin", typeof(decimal));
            dt.Columns.Add("ESI_ER", typeof(decimal));
            dt.Columns.Add("EPF_ER_Share", typeof(decimal));

            var monthName = new DateTime(year, month, 1).ToString("MMMM - yyyy");
            
            var row = dt.NewRow();
            row["OrgName"] = org.Name;
            row["OrgAddress"] = org.Address ?? "";
            row["MonthYear"] = monthName;
            row["EmpName"] = employee.Name;
            row["EmpCode"] = employee.EmployeeCode ?? "--";
            row["Designation"] = employee.Designation ?? "--";
            row["Department"] = employee.Department ?? "--";
            row["Doj"] = employee.JoiningDate?.ToString("dd/MM/yyyy") ?? "--";
            row["BankName"] = employee.BankName ?? "--";
            row["AccNo"] = employee.AccountNumber ?? "--";
            row["Ifsc"] = employee.IfscCode ?? "--";
            row["PfNo"] = employee.EmployeePfNo ?? "--";
            row["EsiNo"] = employee.EmployeeEsicNo ?? "--";

            // Logo path logic
            string logoPath = "";
            if (!string.IsNullOrEmpty(org.LogoUrl))
            {
                var relativePath = org.LogoUrl.TrimStart('/');
                var fullPath = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (System.IO.File.Exists(fullPath))
                {
                    logoPath = new Uri(fullPath).AbsoluteUri;
                }
            }
            row["LogoPath"] = logoPath;

            row["TotalDays"] = salary.TotalDaysInMonth;
            row["PresentDays"] = salary.PresentDays;
            row["LOPDays"] = salary.TotalDaysInMonth > 0 ? (decimal)(salary.TotalDaysInMonth - salary.PresentDays) : 0m;
            
            row["BasicPay"] = salary.BaseBasicPay;
            row["EarnedBasic"] = salary.NetSalary;
            row["GrossEarnings"] = salary.NetSalary + salary.TotalAllowance;
            row["GrossDeduction"] = salary.TotalDeduction;
            row["NetSalary"] = salary.NetPay;

            row["PFWage"] = salary.PFWage;
            row["ESIGross"] = salary.ESIGross;
            row["EPS"] = salary.EPSAmount;
            row["ER_PF"] = salary.PFERAmount;
            row["EDLI"] = salary.EDLIAmount;
            row["Admin"] = salary.PFAdminAmount;
            row["ESI_ER"] = salary.ESIERAmount;
            row["EPF_ER_Share"] = salary.EPFERShare;

            // Format Earnings
            var earnPart = new StringBuilder();
            var earnFull = new StringBuilder();
            var earnActual = new StringBuilder();
            decimal fullGrossEarnings = salary.BaseBasicPay;
            
            // Basic Salary Row
            earnPart.AppendLine("Basic Salary");
            earnFull.AppendLine($"{salary.BaseBasicPay:N0}");
            earnActual.AppendLine($"{salary.NetSalary:N0}");

            if (!string.IsNullOrEmpty(salary.AllowancesDetail))
            {
                var list = JsonConvert.DeserializeObject<List<dynamic>>(salary.AllowancesDetail);
                if (list != null)
                {
                    foreach (var item in list)
                    {
                        if (item == null) continue;
                        string name = (string)item.name;
                        decimal actual = (decimal?)(item.amount) ?? 0m;
                        decimal full = (decimal?)(item.baseAmount) ?? actual;
                        
                        // Fallback logic
                        if (item.baseAmount == null && salary.PresentDays > 0 && salary.TotalDaysInMonth > 0)
                        {
                            full = actual * salary.TotalDaysInMonth / salary.PresentDays;
                        }

                        if (actual > 0 && name != null)
                        {
                            earnPart.AppendLine(name);
                            earnFull.AppendLine($"{full:N0}");
                            earnActual.AppendLine($"{actual:N0}");
                            fullGrossEarnings += full;
                        }
                    }
                }
            }
            row["FullGrossEarnings"] = fullGrossEarnings;
            row["EarningsList"] = ""; // Maintain column schema
            row["EarnParticulars"] = earnPart.ToString();
            row["EarnFull"] = earnFull.ToString();
            row["EarnActual"] = earnActual.ToString();

            // Format Deductions
            var dedPart = new StringBuilder();
            var dedAmt = new StringBuilder();
            var standardDeds = new Dictionary<string, decimal>();

            if (!string.IsNullOrEmpty(salary.DeductionsDetail))
            {
                var list = JsonConvert.DeserializeObject<List<dynamic>>(salary.DeductionsDetail);
                if (list != null)
                {
                    foreach (var item in list)
                    {
                        if (item == null) continue;
                        string name = (string)item.name;
                        decimal amount = (decimal?)(item.amount) ?? 0m;
                        if (amount > 0 && name != null) standardDeds[name] = amount;
                    }
                }
            }

            foreach (var kvp in standardDeds)
            {
                string displayName = kvp.Key;
                dedPart.AppendLine(displayName);
                dedAmt.AppendLine($"{kvp.Value:N0}");
            }
            row["DeductionsList"] = ""; // Maintain column schema
            row["DedParticulars"] = dedPart.ToString();
            row["DedAmount"] = dedAmt.ToString();

            dt.Rows.Add(row);

            var reportPath = Path.Combine(Directory.GetCurrentDirectory(), "ReportTemplate", PaySlipTemplate);
            using var localReport = new LocalReport();
            localReport.ReportPath = reportPath;
            localReport.EnableExternalImages = true;
            localReport.DataSources.Add(new ReportDataSource("PaySlipDataSet", dt));

            return localReport.Render("PDF");
        }

        public byte[] GenerateForm16Pdf(Form16Record record, Employee employee, Organization org)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

            var dt = new DataTable();
            dt.TableName = "Form16DataSet";
            dt.Columns.Add("OrgName");
            dt.Columns.Add("OrgAddress");
            dt.Columns.Add("EmpName");
            dt.Columns.Add("EmpCode");
            dt.Columns.Add("FinancialYear");
            dt.Columns.Add("GrossSalary",    typeof(decimal));
            dt.Columns.Add("TotalDeductions", typeof(decimal));
            dt.Columns.Add("NetPay",          typeof(decimal));
            dt.Columns.Add("FixedGross",      typeof(decimal));
            dt.Columns.Add("EarnedGross",     typeof(decimal));
            dt.Columns.Add("MonthsList");
            dt.Columns.Add("MonthlyGrossList");
            dt.Columns.Add("MonthlyDeductionsList");
            dt.Columns.Add("MonthlyNetList");

            decimal grossSalary     = 0;
            decimal totalDeductions = 0;
            decimal netPay          = 0;
            decimal fixedGross      = 0;
            decimal earnedGross     = 0;

            if (!string.IsNullOrEmpty(record.PartBDetailsJson))
            {
                try
                {
                    var partB = JsonConvert.DeserializeObject<dynamic>(record.PartBDetailsJson);
                    if (partB != null)
                    {
                        grossSalary     = (decimal?)partB.grossSalary     ?? 0m;
                        totalDeductions = (decimal?)partB.totalDeductions  ?? 0m;
                        netPay          = (decimal?)partB.netPay           ?? 0m;
                        fixedGross      = (decimal?)partB.fixedGross       ?? 0m;
                        earnedGross     = (decimal?)partB.earnedGross      ?? 0m;
                    }
                }
                catch { }
            }

            var monthsBuilder = new StringBuilder();
            var grossBuilder = new StringBuilder();
            var dedBuilder = new StringBuilder();
            var netBuilder = new StringBuilder();

            if (!string.IsNullOrEmpty(record.MonthlySalariesJson))
            {
                try
                {
                    var monthlyList = JsonConvert.DeserializeObject<List<dynamic>>(record.MonthlySalariesJson);
                    if (monthlyList != null)
                    {
                        foreach (var m in monthlyList)
                        {
                            string monthName = (string)m.monthName;
                            decimal monthlyGross = (decimal?)m.earnedGross ?? 0m;
                            decimal monthlyDed = (decimal?)m.totalDeductions ?? 0m;
                            decimal monthlyNet = (decimal?)m.netPay ?? 0m;

                            monthsBuilder.AppendLine(monthName);
                            grossBuilder.AppendLine(monthlyGross.ToString("N2"));
                            dedBuilder.AppendLine(monthlyDed.ToString("N2"));
                            netBuilder.AppendLine(monthlyNet.ToString("N2"));
                        }
                    }
                }
                catch { }
            }

            var row = dt.NewRow();
            row["OrgName"]         = org.Name;
            row["OrgAddress"]      = org.Address ?? "";
            row["EmpName"]         = employee.Name;
            row["EmpCode"]         = employee.EmployeeCode ?? "";
            row["FinancialYear"]   = record.FinancialYear;
            row["GrossSalary"]     = grossSalary;
            row["TotalDeductions"] = totalDeductions;
            row["NetPay"]          = netPay;
            row["FixedGross"]      = fixedGross;
            row["EarnedGross"]     = earnedGross;
            row["MonthsList"]      = monthsBuilder.ToString();
            row["MonthlyGrossList"] = grossBuilder.ToString();
            row["MonthlyDeductionsList"] = dedBuilder.ToString();
            row["MonthlyNetList"]  = netBuilder.ToString();

            dt.Rows.Add(row);

            var reportPath = Path.Combine(Directory.GetCurrentDirectory(), "ReportTemplate", "Form_16.rdlc");
            using var localReport = new LocalReport();
            localReport.ReportPath = reportPath;
            localReport.DataSources.Add(new ReportDataSource("Form16DataSet", dt));
            return localReport.Render("PDF");
        }
    }
}
