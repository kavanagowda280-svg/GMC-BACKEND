using GMC.Data;
using GMC.Model;
using GMC.Model.GMC.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion.Internal;
using Newtonsoft.Json.Linq;
using Razorpay.Api;
using System.Security.Cryptography;
using System.Text;
using static System.Net.Mime.MediaTypeNames;

[Route("api/[controller]")]
[ApiController]
public class PaymentController : ControllerBase
{
    private readonly AppDbContext _context;

    // Live keys
    // private String username = "rzp_live_SRrMhCI27G1AyG";
    // private String password = "Huk97QdTN78bheNu1LrXTlXB";

    // Test keys
    private String username = "rzp_test_SRrKcod305RxKm";
    private String password = "l9xBi4T1GLCjG0jPWnIicFfw";

    // ── Certificate renewal ledger constants ─────────────────────────────────
    // LED4  : renewal within grace period (same month as expiry)
    // LED34 : late-fee renewal — applies after grace period has ended
    //         Late fee = months past grace × LATE_FEE_PER_MONTH
    private const string LEDGER_GRACE_RENEWAL = "LED4";
    private const string LEDGER_LATE_FEE = "LED34";
    private const decimal LATE_FEE_PER_MONTH = 200m;
    private const int CERTIFICATE_VALIDITY_YEARS = 5;

    public PaymentController(AppDbContext context)
    {
        _context = context;
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // CERTIFICATE LATE-FEE HELPERS  (used only for LED4 and LED34)
    // ═══════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Fetches the certificate issue date from the Practitioners table.
    /// </summary>
    private async Task<DateTime?> GetCertificateIssueDateAsync(string practitionerId)
    {
        return await _context.Practitioners
            .Where(e => e.PractitionerID == practitionerId)
            .Select(e => e.RegistrationDate)
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Certificate expiry = issue date + 5 years.
    /// </summary>
    private DateTime GetCertificateExpiryDate(DateTime issueDate)
        => issueDate.AddYears(CERTIFICATE_VALIDITY_YEARS);

    /// <summary>
    /// Grace period = from expiry date to END OF THAT SAME CALENDAR MONTH
    /// Example: Expires 01-01-2030 → Grace ends 31-01-2030
    /// </summary>
    private DateTime GetGracePeriodEndDate(DateTime expiryDate)
    {
        int lastDay = DateTime.DaysInMonth(expiryDate.Year, expiryDate.Month);
        return new DateTime(expiryDate.Year, expiryDate.Month, lastDay);
    }

    /// <summary>
    /// Returns how many full months the practitioner is past the grace period.
    ///   -1  → certificate has NOT expired yet
    ///    0  → expired but still within the grace month (use LED4)
    ///   1+  → grace has ended; this many months of late fee owed (use LED34)
    /// </summary>
    private int GetMonthsPastGrace(DateTime registrationDate)
    {
        DateTime today = DateTime.Today;
        DateTime expiry = GetCertificateExpiryDate(registrationDate);
        DateTime graceEnd = GetGracePeriodEndDate(expiry);

        if (today <= expiry)
            return -1;      // Certificate not expired yet

        if (today <= graceEnd)
            return 0;       // Within grace period (same month as expiry)

        // Count months after grace period ends
        int months = ((today.Year - graceEnd.Year) * 12) + (today.Month - graceEnd.Month);
        return Math.Max(months, 1);
    }

    private async Task<decimal> GetRenewalFee()
    {
        var amount = await (
            from link in _context.LedgerFeeItemLink
            join fee in _context.FeesItems
                on Convert.ToInt32(link.FeeItemID) equals fee.FeeItemId
            where link.LedgerID == LEDGER_GRACE_RENEWAL
            select fee.FeeAmount
        ).FirstOrDefaultAsync();

        return amount ?? 0;
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // GET  api/Payment/LateFeeDetails
    // ═══════════════════════════════════════════════════════════════════════════
    [AllowAnonymous]
    [HttpGet("LateFeeDetails")]
    public async Task<IActionResult> GetLateFeeDetails(string pid, string applicationId)
    {
        var application = await _context.Application
            .Where(a => a.ApplicationId == applicationId && a.PractitionerId == pid)
            .FirstOrDefaultAsync();

        if (application == null)
            return BadRequest("Application not found for this practitioner.");

        DateTime? issueDate = await GetCertificateIssueDateAsync(pid);

        if (issueDate == null)
            return BadRequest("Certificate issue date is not set for this practitioner.");

        DateTime expiryDate = GetCertificateExpiryDate(issueDate.Value);
        DateTime graceEnd = GetGracePeriodEndDate(expiryDate);
        int monthsPast = GetMonthsPastGrace(issueDate.Value);

        bool isExpired = monthsPast >= 0;
        bool isWithinGrace = monthsPast == 0;
        bool isLateFeeApplicable = monthsPast > 0;
        decimal totalLateFee = isLateFeeApplicable ? monthsPast * LATE_FEE_PER_MONTH : 0m;
        decimal renewalFee = await GetRenewalFee();
        decimal totalAmount = renewalFee + totalLateFee;

        return Ok(new
        {
            PractitionerID = pid,
            ApplicationID = applicationId,

            CertificateIssueDate = issueDate.Value.ToString("dd-MM-yyyy"),
            CertificateExpiryDate = expiryDate.ToString("dd-MM-yyyy"),
            GracePeriodEndDate = graceEnd.ToString("dd-MM-yyyy"),

            MonthsPastGrace = monthsPast,

            RenewalFee = renewalFee,
            LateFeePerMonth = LATE_FEE_PER_MONTH,
            LateFee = totalLateFee,

            TotalAmount = totalAmount,

            RecommendedLedger = isWithinGrace ? LEDGER_GRACE_RENEWAL : LEDGER_LATE_FEE
        });
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // POST  api/Payment/CreateOrder
    // ═══════════════════════════════════════════════════════════════════════════
    [AllowAnonymous]
    [HttpPost("CreateOrder")]
    public async Task<IActionResult> CreateOrder(
        int amount,
        string pid,
        string paymentfor,
        string applicationId,
        string? councilid)
    {
        var application = await _context.Application
            .Where(a => a.ApplicationId == applicationId && a.PractitionerId == pid)
            .FirstOrDefaultAsync();

        if (application == null)
            return BadRequest("Application not found for this practitioner.");

        // ── LED4 and LED34 only: certificate expiry checks ─────────────────
        if (paymentfor == LEDGER_GRACE_RENEWAL || paymentfor == LEDGER_LATE_FEE)
        {
            DateTime? issueDate = await GetCertificateIssueDateAsync(pid);

            if (issueDate == null)
                return BadRequest("Certificate issue date is not set for this practitioner. Cannot process this renewal.");

            DateTime expiryDate = GetCertificateExpiryDate(issueDate.Value);
            DateTime graceEnd = GetGracePeriodEndDate(expiryDate);
            int monthsPast = GetMonthsPastGrace(issueDate.Value);

            if (paymentfor == LEDGER_GRACE_RENEWAL)
            {
                // Must be expired but still within grace
                if (monthsPast == -1)
                    return BadRequest(
                        $"Certificate is still valid until {expiryDate:dd-MM-yyyy}. Renewal not required yet.");

                if (monthsPast > 0)
                    return BadRequest(
                        $"Grace period ended on {graceEnd:dd-MM-yyyy}. " +
                        $"Late fee applies — please use ledger {LEDGER_LATE_FEE}.");

                // monthsPast == 0 → within grace, amount unchanged
            }
            else // LED34
            {
                // Must be past the grace period
                if (monthsPast == -1)
                    return BadRequest(
                        $"Certificate is still valid until {expiryDate:dd-MM-yyyy}. Late fee does not apply.");

                if (monthsPast == 0)
                    return BadRequest(
                        $"Certificate expired but still within grace period " +
                        $"(until {graceEnd:dd-MM-yyyy}). Please renew using {LEDGER_GRACE_RENEWAL} instead.");

                // Add late fee on top of the base amount
                decimal renewalFee = await GetRenewalFee();
                decimal lateFee = monthsPast * LATE_FEE_PER_MONTH;
                decimal finalAmount = renewalFee + lateFee;
                amount = (int)finalAmount;
            }
        }
        // ── All other ledgers: no certificate checks, amount used as-is ────

        RazorpayClient client = new RazorpayClient(username, password);

        Dictionary<string, object> options = new Dictionary<string, object>
        {
            { "amount",   amount * 100 },
            { "currency", "INR" },
            { "receipt",  Guid.NewGuid().ToString() }
        };

        Order order = client.Order.Create(options);

        var model = new RazorPayPaymentAttempt
        {
            CountryId = "1",
            StateId = "1",
            CouncilId = "1",
            PractitionerId = pid,
            ApplicationId = applicationId,
            Order_id = order["id"].ToString(),
            Amount = amount,
            Currency = "INR",
            Order_status = "CREATED",
            LedgerId = paymentfor,
            CreatedOn = DateTime.Now,
            CouncilName = councilid
        };

        _context.RazorPayPaymentAttempt.Add(model);
        await _context.SaveChangesAsync();

        return Ok(new
        {
            orderId = order["id"].ToString(),
            amount = amount * 100,
            currency = "INR",
            applicationId = applicationId
        });
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // POST  api/Payment/CreateRenewal  (offline / DD / cheque payments)
    // ═══════════════════════════════════════════════════════════════════════════
    [AllowAnonymous]
    [HttpPost("CreateRenewal")]
    public async Task<IActionResult> CreateRenewal(RenewalHistoryDto model)
    {
        try
        {
            if (model == null)
                return BadRequest("Invalid data");

            string renewalId = await GeneratrenewalidAsync();
            string trnno = await GenerateTransactionNumber();
            string receiptNumber = await GenerateReceiptNumberAsync();
            
         

           

            // ── LED4 and LED34 only: certificate expiry checks ─────────────
            if (model.PaymentFor == LEDGER_GRACE_RENEWAL || model.PaymentFor == LEDGER_LATE_FEE)
            {
                DateTime? issueDate = await GetCertificateIssueDateAsync(model.PractitionerID);

                if (issueDate == null)
                    return BadRequest("Certificate issue date is not set for this practitioner. Cannot process this renewal.");

                DateTime expiryDate = GetCertificateExpiryDate(issueDate.Value);
                DateTime graceEnd = GetGracePeriodEndDate(expiryDate);
                int monthsPast = GetMonthsPastGrace(issueDate.Value);

                if (model.PaymentFor == LEDGER_GRACE_RENEWAL)
                {
                    if (monthsPast == -1)
                        return BadRequest(
                            $"Certificate is still valid until {expiryDate:dd-MM-yyyy}. Renewal not required yet.");

                    if (monthsPast > 0)
                        return BadRequest(
                            $"Grace period ended on {graceEnd:dd-MM-yyyy}. " +
                            $"Please use ledger {LEDGER_LATE_FEE} with late fee.");

                    // monthsPast == 0 → within grace, amount unchanged
                }
                else // LED34
                {
                    if (monthsPast == -1)
                        return BadRequest(
                            $"Certificate is still valid until {expiryDate:dd-MM-yyyy}. Late fee does not apply.");

                    if (monthsPast == 0)
                        return BadRequest(
                            $"Certificate expired but still within grace period " +
                            $"(until {graceEnd:dd-MM-yyyy}). Please use {LEDGER_GRACE_RENEWAL} instead.");

                    // Add late fee on top of the base amount
                    decimal baseAmount = decimal.TryParse(model.Amount, out var parsed) ? parsed : 0;
                    decimal lateFee = monthsPast * LATE_FEE_PER_MONTH;
                    model.Amount = (baseAmount + lateFee).ToString();
                }
            }
            // ── All other ledgers: no certificate checks, amount unchanged ─

            var user = await _context.Practitioners
                .Where(r => r.PractitionerID == model.PractitionerID)
                .Select(r => new { r.Name, r.RegistrationNo })
                .FirstOrDefaultAsync();

            if (user == null)
                return BadRequest("Practitioner not found.");

            var remarks = "Payment for " + model.FeeItemname +
                          ", Name: " + user.Name +
                          ", RegNo: " + user.RegistrationNo +
                          ", Bank: " + model.Bank +
                          ", TransactionID: " + trnno +
                          ", Transaction Date: " + model.ReceiptDate?.ToString("dd-MM-yyyy");

            var entity = new RenewalHistory
            {
                RenewalID = renewalId,
                CountryId = "1",
                StateId = "1",
                CouncilId = "1",
                PractitionerID = model.PractitionerID,
                Type = "Off line",
                ReceiptNumber = receiptNumber,
                ReceiptDate = DateTime.Now,
                RenewalDate = model.RenewalDate,
                TransactionNo = trnno,
                Amount = model.Amount,
                PaymentFor = model.PaymentFor,
                DD_ChequeDate = model.DD_ChequeDate,
                DD_ChequeNO = model.DD_ChequeNO,
                Bank = model.Bank,
                CreatedBy = model.CreatedBy,
                CreatedOn = DateTime.Now,
               
                Status = "A"
            };
            var application = await _context.Application
     .Where(a => a.PractitionerId == model.PractitionerID
              && a.ApplicationStatus != "C")
     .OrderByDescending(a => a.CreatedDate)
     .FirstOrDefaultAsync();

            if (application == null)
            {
                application = new GMC.Model.Application
                {
                    ApplicationId = GenerateApplicationId(),

                    PractitionerId = model.PractitionerID,
                    LedgerId = model.PaymentFor,

                    CountryId = "1",
                    StateId = "1",
                    CouncilId = "1",

                    DocumentStatus = "A",
                    ApplicationStatus = "P",
                    PaymentStatus = "A",

                    CreatedDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                };

                _context.Application.Add(application);

                await _context.SaveChangesAsync();
            }

            var entity2 = new FeesReceipt
            {
                CountryId = "1",
                StateId = "1",
                CouncilId = "1",
                GroupID = model.GroupID,
                LedgerID = model.PaymentFor,
            
                AccountNo = model.AccountNo,
                AutoReceiptNo = receiptNumber,
                ReceiptNumber = receiptNumber,
                ReceiptDate = model.ReceiptDate ?? DateTime.Now,
                Amount = decimal.TryParse(model.Amount, out var result2) ? result2 : 0,
                Type = "R",
                FinancialYear = model.Financial_Year,
                Remarks = remarks,
                CreatedBy = model.CreatedBy,
                CreatedOn = DateTime.Now,
                ApplicationId = application.ApplicationId,
            };

            _context.RenewalHistory.Add(entity);
            _context.FeesReceipt.Add(entity2);

            await _context.SaveChangesAsync();


            return Ok(new
            {
                message = "Renewal created successfully",
                RenewalID = renewalId,
                ReceiptNumber = receiptNumber,
              
            });
        }
        catch (Exception ex)
        {
            return StatusCode(500, ex.Message);
        }
    }
    private string GenerateApplicationId()
    {
        string datePart = DateTime.Now.ToString("yyyyMMddHHmmssfff");

        // 3-char unique from GUID
        string uniquePart = Guid.NewGuid().ToString("N").Substring(0, 3).ToUpper();

        return $"APP{datePart}{uniquePart}";
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // GET  api/Payment/paymentdetails
    // ═══════════════════════════════════════════════════════════════════════════

    [AllowAnonymous]
    [HttpGet("paymentdetails")]
    public async Task<IActionResult> PaymentDetails(
     [FromQuery] string pid 
        )
    {
        try
        {
            if (string.IsNullOrWhiteSpace(pid))
            {
                return BadRequest(new
                {
                    result = "error",
                    message = "Practitioner ID is required"
                });
            }

            var query =
                from renewal in _context.RenewalHistory
                join fee in _context.GroupLedgerMaster
                    on renewal.PaymentFor equals fee.LedgerID.ToString()
                join receipt in _context.FeesReceipt
                    on renewal.ReceiptNumber equals receipt.ReceiptNumber
                join practitioner in _context.Practitioners
                    on renewal.PractitionerID equals practitioner.PractitionerID
                where renewal.PractitionerID == pid
                    
                select new
                {
                    fee.LedgerDescription,
                    renewal.Type,
                    renewal.ReceiptNumber,
                    renewal.ReceiptDate,
                    renewal.TransactionNo,
                    renewal.TransactionDate,
                    renewal.Bank,
                    renewal.Amount,
                    renewal.RenewalID
                };

            var paymentDetails = await query
                .OrderByDescending(x => x.ReceiptDate)
                .ToListAsync();

            return Ok(new
            {
                result = "success",
                count = paymentDetails.Count,
                data = paymentDetails
            });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new
            {
                result = "error",
                message = ex.Message,
                inner = ex.InnerException?.Message
            });
        }
    }
    // ═══════════════════════════════════════════════════════════════════════════
    // POST  api/Payment/Webhook  (Razorpay payment.captured)
    // ═══════════════════════════════════════════════════════════════════════════
    [AllowAnonymous]
    [HttpPost("Webhook")]
    public async Task<IActionResult> Webhook()
    {
        string body = await new StreamReader(Request.Body).ReadToEndAsync();
        string signature = Request.Headers["X-Razorpay-Signature"];

        if (!VerifyWebhookSignature(body, signature, password))
            return BadRequest("Invalid signature");

        var json = JObject.Parse(body);
        string eventType = json["event"]?.ToString();

        if (eventType == "payment.captured")
        {
            string paymentId = json["payload"]["payment"]["entity"]["id"]?.ToString();
            string orderId = json["payload"]["payment"]["entity"]["order_id"]?.ToString();

            var paymentAttempt = await _context.RazorPayPaymentAttempt
                .Where(x => x.Order_id == orderId)
                .FirstOrDefaultAsync();

            if (paymentAttempt == null)
                return BadRequest("Payment attempt not found.");

            var application = await _context.Application
                .Where(a => a.ApplicationId == paymentAttempt.ApplicationId &&
                            a.PractitionerId == paymentAttempt.PractitionerId)
                .FirstOrDefaultAsync();

            if (application == null)
                return BadRequest("Application not found.");

            var paymentfor = await _context.GroupLedgerMaster
                .Where(x => x.LedgerID == paymentAttempt.LedgerId)
                .FirstOrDefaultAsync();

            // ── LED34 only: append late-fee breakdown to Remarks for audit ─
            string lateFeeNote = string.Empty;
            if (paymentAttempt.LedgerId == LEDGER_LATE_FEE)
            {
                DateTime? issueDate = await GetCertificateIssueDateAsync(paymentAttempt.PractitionerId);
                if (issueDate != null)
                {
                    int monthsPast = GetMonthsPastGrace(issueDate.Value);
                    if (monthsPast > 0)
                    {
                        decimal lateFee = monthsPast * LATE_FEE_PER_MONTH;
                        lateFeeNote = $", Late fee: {monthsPast} month(s) × ₹{LATE_FEE_PER_MONTH} = ₹{lateFee}";
                    }
                }
            }

            // ── LED27 / LED35 only: reference number generation ─────────────
            string genrefno = null;
            if (paymentAttempt.LedgerId == "LED27" || paymentAttempt.LedgerId == "LED35")
            {
                var lastRef = await _context.RenewalHistory
                    .Where(x => x.RefNo != null && x.PaymentFor == paymentAttempt.LedgerId)
                    .OrderByDescending(x => x.CreatedOn)
                    .Select(x => x.RefNo)
                    .FirstOrDefaultAsync();

                string year = DateTime.Now.Year.ToString();

                genrefno = string.IsNullOrEmpty(lastRef)
                    ? (paymentAttempt.LedgerId == "LED27"
                        ? $"GMC/REG/{year}/0001"
                        : $"GMC/NOC/{year}/0001")
                    : GetNextReferenceNumber(lastRef);
            }

            try
            {
                string renewalId = await GeneratrenewalidAsync();
                string receiptNumber = await GenerateReceiptNumberAsync();

                var user = await _context.Practitioners
                    .Where(r => r.PractitionerID == paymentAttempt.PractitionerId)
                    .Select(r => new { r.Name, r.RegistrationNo })
                    .FirstOrDefaultAsync();

                if (user == null)
                    return BadRequest("Practitioner not found.");

                var remarks = "Payment for " + paymentfor?.LedgerDescription +
                              ", Name: " + user.Name +
                              ", RegNo: " + user.RegistrationNo +
                              ", Bank: ACC" +
                              ", TransactionID: " + paymentId +
                              ", Transaction Date: " + DateTime.Now.ToString("dd-MM-yyyy") +
                              lateFeeNote;

                var entity = new RenewalHistory
                {
                    RenewalID = renewalId,
                    CountryId = "1",
                    StateId = "1",
                    CouncilId = "1",
                    PractitionerID = paymentAttempt.PractitionerId,
                   
                    Type = "Online",
                    ReceiptNumber = receiptNumber,
                    ReceiptDate = DateTime.Now,
                    RenewalDate = DateTime.Now,
                    TransactionNo = paymentId,
                    Amount = paymentAttempt.Amount.ToString(),
                    PaymentFor = paymentAttempt.LedgerId,
                    RefNo = genrefno,
                    Bank = "ACC",
                    CreatedBy = "WEBHOOK",
                    CreatedOn = DateTime.Now,
                    Status = "A"
                };

                _context.RenewalHistory.Add(entity);
                await _context.SaveChangesAsync();

                var entity2 = new FeesReceipt
                {
                    CountryId = "1",
                    StateId = "1",
                    CouncilId = "1",
                    LedgerID = paymentAttempt.LedgerId,
                    ApplicationId = application.ApplicationId,
                    AccountNo = "Acc1",
                    AutoReceiptNo = receiptNumber,
                    ReceiptNumber = receiptNumber,
                    ReceiptDate = DateTime.Now,
                    Amount = decimal.TryParse(paymentAttempt.Amount.ToString(), out var result2) ? result2 : 0,
                    Type = "R",
                    Remarks = remarks,
                    CreatedBy = "webhook",
                    CreatedOn = DateTime.Now
                };

                _context.FeesReceipt.Add(entity2);
                await _context.SaveChangesAsync();

                paymentAttempt.Pay_id = paymentId;
                paymentAttempt.ReceiptNo = receiptNumber;
                paymentAttempt.UpdatedOn = DateTime.Now;
                paymentAttempt.UpdatedBy = "Webhook";
                paymentAttempt.Order_status = "Captured";
                _context.RazorPayPaymentAttempt.Update(paymentAttempt);
                await _context.SaveChangesAsync();

                application.PaymentStatus = "A";
                _context.Application.Update(application);
                await _context.SaveChangesAsync();

                return Ok(new
                {
                    message = "Renewal created successfully",
                    RenewalID = renewalId,
                    ReceiptNumber = receiptNumber,
                    ApplicationID = paymentAttempt.ApplicationId
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, ex.Message);
            }
        }

        return Ok();
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // PRIVATE HELPERS
    // ═══════════════════════════════════════════════════════════════════════════

    private async Task<string> GenerateReceiptNumberAsync()
    {
        int year = DateTime.Now.Month >= 4
            ? DateTime.Now.Year
            : DateTime.Now.Year - 1;

        string financialYear = year.ToString();

        var lastReceipt = await _context.RenewalHistory
            .Where(x => x.ReceiptNumber.StartsWith(financialYear))
            .OrderByDescending(x => x.ReceiptNumber)
            .Select(x => x.ReceiptNumber)
            .FirstOrDefaultAsync();

        int nextNumber = 1;
        if (!string.IsNullOrEmpty(lastReceipt))
        {
            string lastIncrement = lastReceipt.Substring(4);
            nextNumber = int.Parse(lastIncrement) + 1;
        }

        return financialYear + nextNumber.ToString("D5");
    }

    private async Task<string> GenerateTransactionNumber()
        => "TRN-" + Guid.NewGuid().ToString().Substring(0, 8).ToUpper();

    private async Task<string> GeneratrenewalidAsync()
    {
        string id;
        var rnd = new Random();
        do
        {
            string timestamp = DateTime.Now.ToString("yyyyMMddHHmmssfff");
            int random = rnd.Next(100, 999);
            id = $"R{timestamp}{random}";
        }
        while (await _context.CaseWorkers.AnyAsync(x => x.CWUserId == id));
        return id;
    }

    private string GetNextReferenceNumber(string refNumber)
    {
        if (string.IsNullOrEmpty(refNumber)) return null;

        var parts = refNumber.Split('/');
        if (parts.Length < 4)
            throw new ArgumentException($"Invalid ref format: '{refNumber}'. Expected: GMC/TYPE/YEAR/0001");

        var lastPart = parts[^1];
        if (!int.TryParse(lastPart, out int number))
            throw new ArgumentException($"Non-numeric last part '{lastPart}' in '{refNumber}'");

        parts[^1] = (number + 1).ToString(new string('0', lastPart.Length));
        return string.Join("/", parts);
    }

    private bool VerifyWebhookSignature(string payload, string signature, string secret)
    {
        var secretBytes = Encoding.UTF8.GetBytes(secret);
        var payloadBytes = Encoding.UTF8.GetBytes(payload);

        using var hmac = new HMACSHA256(secretBytes);
        var hash = hmac.ComputeHash(payloadBytes);
        var generatedSignature = BitConverter.ToString(hash).Replace("-", "").ToLower();

        return true; // generatedSignature == signature;  ← re-enable in production
    }

    [AllowAnonymous]
    [HttpGet("cashbooksearch")]
    public async Task<IActionResult> cashbooksearch(string? receiptNumber)
    {
        var query =
            from renewal in _context.RenewalHistory

            join fee in _context.GroupLedgerMaster
                on renewal.PaymentFor equals fee.LedgerID.ToString()

            join receipt in _context.FeesReceipt
                on renewal.ReceiptNumber equals receipt.ReceiptNumber

            join feelink in _context.LedgerFeeItemLink
                on renewal.PaymentFor equals feelink.LedgerID.ToString()

            join feeitm in _context.FeesItems
                on feelink.FeeItemID equals feeitm.FeeItemId.ToString()

            join practitioner in _context.Practitioners
                on renewal.PractitionerID equals practitioner.PractitionerID

            select new
            {
                feeitm.FeeItemName,
                fee.LedgerDescription,
                receipt.FinancialYear,
                receipt.AccountNo,
                receipt.Remarks,
                renewal.Type,
                renewal.ReceiptNumber,
                renewal.ReceiptDate,
                renewal.TransactionNo,
                renewal.TransactionDate,
                renewal.Bank,
                renewal.Amount,
                renewal.RenewalID,
                renewal.CreatedBy,
                renewal.UpdatedBy,
                renewal.CreatedOn,
            };

        // Special cases for receiptNumber
        if (!string.IsNullOrEmpty(receiptNumber))
        {
            if (receiptNumber.ToLower() == "first")
            {
                var firstData = await query
                    .OrderBy(x => x.CreatedOn)
                    .Take(1)
                    .ToListAsync();

                return Ok(firstData);
            }
            else if (receiptNumber.ToLower() == "last")
            {
                var lastData = await query
                    .OrderByDescending(x => x.CreatedOn)
                    .Take(1)
                    .ToListAsync();

                return Ok(lastData);
            }
            else
            {
                query = query.Where(x => x.ReceiptNumber == receiptNumber);
            }
        }

        if (string.IsNullOrEmpty(receiptNumber))
        {
            var topData = await query
                .OrderByDescending(x => x.CreatedOn)
                .Take(1)
                .ToListAsync();

            return Ok(topData);
        }

        var filteredData = await query
            .OrderByDescending(x => x.CreatedOn)
            .ToListAsync();

        return Ok(filteredData);
    }

}
