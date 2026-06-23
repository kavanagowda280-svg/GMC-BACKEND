using GMC.Data;
using GMC.Model;
using iText.Barcodes;
using iText.IO.Font.Constants;
using iText.IO.Image;
using iText.Kernel.Colors;
using iText.Kernel.Font;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Draw;
using iText.Layout;
using iText.Layout.Borders;
using iText.Layout.Element;
using iText.Layout.Properties;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Razorpay.Api;
using System.Collections.Concurrent;



namespace GMC.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class CertificatesController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IWebHostEnvironment _environment;
        private static int counter = 1;

        private static Dictionary<string, string> practitionerRenewalMap = new Dictionary<string, string>();
        private static Dictionary<string, int> dailyCounter = new Dictionary<string, int>();

        public CertificatesController(AppDbContext context, IWebHostEnvironment environment)
        {
            _context = context;
            _environment = environment;
        }

        [AllowAnonymous]
        [HttpGet("printcertificate")]
        public async Task<IActionResult> GenerateReceipt(string rid, string pid)
        {
            var payment = (from r in _context.RenewalHistory
                           join p in _context.Practitioners
                           on r.PractitionerID equals p.PractitionerID
                           join a in _context.Application
                                on r.PractitionerID equals a.PractitionerId
                           where r.RenewalID == rid && r.PractitionerID == pid
                           select new
                           {
                               r.Amount,
                               r.PaymentFor,
                               r.ReceiptNumber,
                               r.ReceiptDate,
                               p.Name,
                               p.RegistrationNo,
                               p.RegistrationDate,
                               p.photo,
                               p.practsign,
                               p.Gender,
                               p.barcode,
                               a.ApplicationId,
                               a.ApplicationStatus

                           }).FirstOrDefault();

            if (payment == null)
                return NotFound("Receipt not found");
            var app = await _context.Application
            .FirstOrDefaultAsync(x => x.ApplicationId == payment.ApplicationId);




            if (payment.PaymentFor == "LED5")


            {
                var practitioner = await _context.Practitioners
                    .FirstOrDefaultAsync(p => p.PractitionerID == pid);



                var title = practitioner.Title;

                string fullName = $"{(title?.EndsWith(".") == true ? title : title + ".")}{practitioner.Name}".Trim().ToUpper();


                if (practitioner == null)
                    return NotFound("Practitioner not found");

                var education = await (from e in _context.EducationInfo
                                       join c in _context.CourseMaster
                                       on e.SubCode equals c.CourseId
                                       join u in _context.University
                                       on e.UniversityId equals u.UniversityId
                                       where e.PractitionerID == pid
                                       select new
                                       {
                                           e.EducationName,
                                           e.MonthOfPassing,
                                           e.YearOfPassing,
                                           c.CourseDescription,
                                           u.UniversityName
                                       })
                       .ToListAsync();




                string qualification = string.Join(", ",
                                education.Select(x => $"{x.EducationName}" + "(" + $"{x.CourseDescription}" + ") (" + x.UniversityName + ") " + GetMonthName(Convert.ToInt32(x.MonthOfPassing)) + "," + x.YearOfPassing));

                string templatePath = System.IO.Path.Combine(
                    _environment.WebRootPath,
                    "Upload",
                    "certificates",
                    "Registration certificate.pdf"
                );

                using (MemoryStream ms = new MemoryStream())
                {
                    var reader = new PdfReader(templatePath);
                    var writer = new PdfWriter(ms);
                    var pdf = new PdfDocument(reader, writer);
                    var document = new Document(pdf);

                    PdfFont font = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);

                    // Get page size for grid
                    var pageSize = pdf.GetFirstPage().GetPageSize();
                    float pageWidth = pageSize.GetWidth();
                    float pageHeight = pageSize.GetHeight();

                    // Registration Number
                    document.ShowTextAligned(
                        new Paragraph(practitioner.RegistrationNo ?? "")
                            .SetFont(font)
                            .SetFontSize(11),
                        190, 615,
                        TextAlignment.LEFT
                    );


                    // Name
                    document.ShowTextAligned(
                       new Paragraph(fullName)
                      .SetFont(font)
                      .SetFontSize(11)
                      .SetFontColor(ColorConstants.BLACK),
                      180, 483,
                      TextAlignment.LEFT
                    );

                    // Qualification


                    float[] startX = { 340, 100, 100 };
                    float[] endX = { 510, 510, 510 };
                    float[] startY = { 460, 430, 402 };

                    string text = qualification?.ToUpper() ?? "";

                    // Split text into words (IMPORTANT)
                    string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

                    int wordIndex = 0;

                    for (int i = 0; i < 3; i++)
                    {
                        if (wordIndex >= words.Length)
                            break;

                        float maxWidth = endX[i] - startX[i];

                        string line = "";

                        while (wordIndex < words.Length)
                        {
                            string nextWord = words[wordIndex];

                            string testLine = string.IsNullOrEmpty(line)
                                ? nextWord
                                : line + " " + nextWord;

                            float textWidth = font.GetWidth(testLine, 11);

                            // If fits → add word
                            if (textWidth <= maxWidth)
                            {
                                line = testLine;
                                wordIndex++;
                            }
                            else
                            {
                                // If even single word doesn't fit → force place it
                                if (string.IsNullOrEmpty(line))
                                {
                                    line = nextWord;
                                    wordIndex++;
                                }
                                break;
                            }
                        }

                        // Draw text line
                        document.ShowTextAligned(
                            new Paragraph(line)
                                .SetFont(font)
                                .SetFontSize(11)
                                .SetFontColor(ColorConstants.BLACK),
                            startX[i],
                            startY[i],
                            TextAlignment.LEFT
                        );
                    }



                    // Registration Date
                    document.ShowTextAligned(
                        new Paragraph(practitioner.RegistrationDate?.ToString("dd MMM yyyy") ?? "")
                            .SetFont(font)
                            .SetFontSize(11)
                            .SetFontColor(ColorConstants.BLACK),
                        160, 222,
                        TextAlignment.LEFT
                    );

                    // PHOTO
                    if (!string.IsNullOrEmpty(practitioner.photo))
                    {
                        string photoPath = System.IO.Path.Combine(
                            _environment.WebRootPath,
                            "Upload",
                            "PractitionerPhotos",
                            "1", "2", "2",
                            practitioner.photo
                        );

                        if (System.IO.File.Exists(photoPath))
                        {
                            ImageData imgData = ImageDataFactory.Create(photoPath);

                            var img = new Image(imgData)
                                .ScaleAbsolute(105f, 130f)
                                .SetFixedPosition(395f, 535f);

                            document.Add(img);
                        }
                    }

                    // Bar code


                    if (!string.IsNullOrEmpty(practitioner.barcode))
                    {
                        string barcodePath = System.IO.Path.Combine(
                            _environment.WebRootPath,
                             "Upload",
                            "PractitionerPhotos",
                            "1", "2", "2",
                            practitioner.barcode
                        );

                        if (System.IO.File.Exists(barcodePath))
                        {
                            ImageData barcodeData = ImageDataFactory.Create(barcodePath);

                            var barcodeImg = new Image(barcodeData)
                                .ScaleAbsolute(90f, 90f)   // adjust size
                                .SetFixedPosition(270f, 120f); // bottom position

                            document.Add(barcodeImg);
                        }
                    }


                    document.Close();

                    if (app != null && app.ApplicationStatus == "A")
                    {
                        app.ApplicationStatus = "C";
                        await _context.SaveChangesAsync();
                    }

                    return File(ms.ToArray(), "application/pdf", "Registration Certificate.pdf");
                }
            }
            else if (payment.PaymentFor == "LED6")


            {
                var practitioner = await _context.Practitioners
                    .FirstOrDefaultAsync(p => p.PractitionerID == pid);



                var title = practitioner.Title;

                string fullName = $"{(title?.EndsWith(".") == true ? title : title + ".")}{practitioner.Name}".Trim().ToUpper();




                var additionalEducation = await (
                    from e in _context.AdditionalDegreeHistory
                    join c in _context.CourseMaster
                       on e.CourseId equals c.CourseId
                    join u in _context.University
         on e.UniversityId equals u.UniversityId
                    where e.PractitionerId == pid
                    select new
                    {
                        c.CourseDescription,
                        u.UniversityName,
                        e.MonthOfPassing,
                        e.YearOfPassing
                    }
               ).ToListAsync();
                string qualification = string.Join(", ",
                additionalEducation.Select(x => $"{x.CourseDescription} ({x.UniversityName}) " + $"{GetMonthName(Convert.ToInt32(x.MonthOfPassing))},{x.YearOfPassing}"));
                string templatePath = System.IO.Path.Combine(
                    _environment.WebRootPath,
                    "Upload",
                    "certificates",
                    "Registration certificate.pdf"
                );

                using (MemoryStream ms = new MemoryStream())
                {
                    var reader = new PdfReader(templatePath);
                    var writer = new PdfWriter(ms);
                    var pdf = new PdfDocument(reader, writer);
                    var document = new Document(pdf);

                    PdfFont font = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);
                    PdfFont boldFont = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);

                    // Get page size for grid
                    var pageSize = pdf.GetFirstPage().GetPageSize();
                    float pageWidth = pageSize.GetWidth();
                    float pageHeight = pageSize.GetHeight();



                    document.ShowTextAligned(
                        new Paragraph("ADDITIONAL DEGREE")
                            .SetFont(boldFont)
                            .SetFontSize(12)
                            .SetFontColor(ColorConstants.BLACK), // optional color
                        290, 572, // 🔥 adjust position (top center)
                        TextAlignment.CENTER
                    );



                    // Registration Number
                    document.ShowTextAligned(
                        new Paragraph(practitioner.RegistrationNo ?? "")
                            .SetFont(font)
                            .SetFontSize(11),
                        190, 615,
                        TextAlignment.LEFT
                    );


                    // Name
                    document.ShowTextAligned(
                       new Paragraph(fullName)
                      .SetFont(font)
                      .SetFontSize(11)
                      .SetFontColor(ColorConstants.BLACK),
                      180, 483,
                      TextAlignment.LEFT
                    );


                    // Qualification


                    float[] startX = { 340, 100, 100 };
                    float[] endX = { 510, 510, 510 };
                    float[] startY = { 460, 430, 402 };

                    string text = qualification?.ToUpper() ?? "";

                    // Split text into words (IMPORTANT)
                    string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

                    int wordIndex = 0;

                    for (int i = 0; i < 3; i++)
                    {
                        if (wordIndex >= words.Length)
                            break;

                        float maxWidth = endX[i] - startX[i];

                        string line = "";

                        while (wordIndex < words.Length)
                        {
                            string nextWord = words[wordIndex];

                            string testLine = string.IsNullOrEmpty(line)
                                ? nextWord
                                : line + " " + nextWord;

                            float textWidth = font.GetWidth(testLine, 11);

                            // If fits → add word
                            if (textWidth <= maxWidth)
                            {
                                line = testLine;
                                wordIndex++;
                            }
                            else
                            {
                                // If even single word doesn't fit → force place it
                                if (string.IsNullOrEmpty(line))
                                {
                                    line = nextWord;
                                    wordIndex++;
                                }
                                break;
                            }
                        }

                        // Draw text line
                        document.ShowTextAligned(
                            new Paragraph(line)
                                .SetFont(font)
                                .SetFontSize(11)
                                .SetFontColor(ColorConstants.BLACK),
                            startX[i],
                            startY[i],
                            TextAlignment.LEFT
                        );
                    }



                    // Registration Date
                    document.ShowTextAligned(
                        new Paragraph(practitioner.RegistrationDate?.ToString("dd MMM yyyy") ?? "")
                            .SetFont(font)
                            .SetFontSize(11)
                            .SetFontColor(ColorConstants.BLACK),
                        160, 222,
                        TextAlignment.LEFT
                    );

                    // PHOTO
                    if (!string.IsNullOrEmpty(practitioner.photo))
                    {
                        string photoPath = System.IO.Path.Combine(
                            _environment.WebRootPath,
                            "Upload",
                            "PractitionerPhotos",
                            "1", "2", "2",
                            practitioner.photo
                        );

                        if (System.IO.File.Exists(photoPath))
                        {
                            ImageData imgData = ImageDataFactory.Create(photoPath);

                            var img = new Image(imgData)
                                .ScaleAbsolute(105f, 130f)
                                .SetFixedPosition(395f, 535f);

                            document.Add(img);
                        }
                    }

                    // Bar code


                    if (!string.IsNullOrEmpty(practitioner.barcode))
                    {
                        string barcodePath = System.IO.Path.Combine(
                            _environment.WebRootPath,
                             "Upload",
                            "PractitionerPhotos",
                            "1", "2", "2",
                            practitioner.barcode
                        );

                        if (System.IO.File.Exists(barcodePath))
                        {
                            ImageData barcodeData = ImageDataFactory.Create(barcodePath);

                            var barcodeImg = new Image(barcodeData)
                                .ScaleAbsolute(90f, 90f)   // adjust size
                                .SetFixedPosition(270f, 120f); // bottom position

                            document.Add(barcodeImg);
                        }
                    }


                    document.Close();

                    if (app != null && app.ApplicationStatus == "A")
                    {
                        app.ApplicationStatus = "C";
                        await _context.SaveChangesAsync();
                    }

                    return File(ms.ToArray(), "application/pdf", "additional degree Certificate.pdf");
                }
            }

            else if (payment.PaymentFor == "LED8")

            {
                var practitioner = await _context.Practitioners
                     .FirstOrDefaultAsync(p => p.PractitionerID == pid);

                if (practitioner == null)
                    return NotFound("Practitioner not found");

                var education = await _context.EducationInfo
                    .FirstOrDefaultAsync(e => e.PractitionerID == pid);

                if (education == null)
                    return NotFound("Education info not found");

                var college = await _context.College
                    .FirstOrDefaultAsync(c => c.ColId == education.CollegeID);

                var university = await _context.University
                    .FirstOrDefaultAsync(u => u.UniversityId == education.UniversityId);


                var address = await _context.Address
                    .FirstOrDefaultAsync(a => a.ClientID == practitioner.PractitionerID);

                string cityName = address?.City ?? "";
                string stateName = "";
                if (address != null)
                {
                    var state = await _context.StateMaster
                        .FirstOrDefaultAsync(s => s.StateId == address.StateId);
                    stateName = state?.StateName ?? "";
                }

                string universityName = university?.UniversityName ?? "";
                //string yearOfPassing = education.YearOfPassing?.ToString() ?? "";

                string monthYear = (int.TryParse(education?.MonthOfPassing, out int m) && m >= 1 && m <= 12 && education.YearOfPassing != null)
                   ? $"{System.Globalization.CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedMonthName(m)}'{education.YearOfPassing}"
                   : string.Empty;



                // Format registration date as "MMM yyyy" like "Feb 2026"
                string registrationDate = practitioner.RegistrationDate.HasValue
                    ? practitioner.RegistrationDate.Value.ToString("MMM yyyy")
                    : "";

                string regDateFormat2 = practitioner.RegistrationDate.HasValue
                ? practitioner.RegistrationDate.Value.ToString("dd-MMM-yyyy")
                   : "";

                // Format 3: 16-Feb-2025 (can use same as format2)
                string regDateFormat3 = practitioner.RegistrationDate.HasValue
                    ? practitioner.RegistrationDate.Value.ToString("dd-MMM-yyyy")
                    : "";

                string templatePath = System.IO.Path.Combine(_environment.WebRootPath, "Upload", "certificates", "PRC certificate.pdf");

                using (MemoryStream ms = new MemoryStream())
                {
                    var reader = new PdfReader(templatePath);
                    var writer = new PdfWriter(ms);
                    var pdf = new PdfDocument(reader, writer);
                    var document = new Document(pdf);

                    PdfFont font = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);

                    PdfPage page = pdf.GetPage(1);
                    float pageWidth = page.GetPageSize().GetWidth();
                    float pageHeight = page.GetPageSize().GetHeight();



                    // Add practitioner info
                    document.ShowTextAligned(
                        new Paragraph(practitioner.RegistrationNo ?? "")
                        .SetFont(font)
                        .SetFontSize(11),
                        230, 525, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    document.ShowTextAligned(
                        new Paragraph((practitioner.Name ?? "").ToUpper())
                        .SetFont(font)
                        .SetFontSize(11),
                        330, 488, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    // University and Year of Passing
                    document.ShowTextAligned(
                        new Paragraph(universityName.ToUpper())
                        .SetFont(font)
                        .SetFontSize(11),
                        120, 437, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    document.ShowTextAligned(
                        new Paragraph(monthYear)
                        .SetFont(font)
                        .SetFontSize(11),
                        400, 437, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    // City, State
                    document.ShowTextAligned(
                        new Paragraph($"{cityName}, {stateName}".ToUpper())
                        .SetFont(font)
                        .SetFontSize(11),
                        110, 460, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    document.ShowTextAligned(
                        new Paragraph(regDateFormat2.ToUpper())
                        .SetFont(font)
                        .SetFontSize(11),
                         100, 211, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    document.ShowTextAligned(
                        new Paragraph(regDateFormat3.ToUpper())
                        .SetFont(font)
                        .SetFontSize(11),
                        130, 102, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    if (!string.IsNullOrEmpty(practitioner.barcode))
                    {
                        string barcodePath = System.IO.Path.Combine(
                            _environment.WebRootPath,
                             "Upload",
                            "PractitionerPhotos",
                            "1", "2", "2",
                            practitioner.barcode
                        );

                        if (System.IO.File.Exists(barcodePath))
                        {
                            ImageData barcodeData = ImageDataFactory.Create(barcodePath);

                            var barcodeImg = new Image(barcodeData)
                                .ScaleAbsolute(90f, 50f)   // adjust size
                                .SetFixedPosition(270f, 120f); // bottom position

                            document.Add(barcodeImg);
                        }
                    }



                    document.Close();

                    return File(ms.ToArray(), "application/pdf", "PRC certificate.pdf");
                }
            }

            else if (payment.PaymentFor == "LED27")
            {
                var practitioner = await _context.Practitioners
                    .FirstOrDefaultAsync(p => p.PractitionerID == pid);

                if (practitioner == null)
                    return NotFound("Practitioner not found");

                var education = await _context.EducationInfo
                    .Where(e => e.PractitionerID == pid)
                    .ToListAsync();

                var council = await _context.JCouncilMaster
                    .FirstOrDefaultAsync(c => c.CouncilId == practitioner.CouncilId);

                var renewal = await _context.RenewalHistory
             .Where(r => r.PractitionerID == pid && !string.IsNullOrEmpty(r.RefNo))
                 .OrderByDescending(r => r.RenewalID)
              .FirstOrDefaultAsync();

                string qualification = string.Join(", ", education.Select(e => e.EducationName));

                string templatePath = System.IO.Path.Combine(_environment.WebRootPath, "Upload", "certificates", "NOC_Format.pdf");

                string genderWord = practitioner.Gender != null && practitioner.Gender.ToString() == "2" ? "her" : "his";
                string referenceNo = renewal?.RefNo ?? "";
                using (MemoryStream ms = new MemoryStream())
                {
                    var reader = new PdfReader(templatePath);
                    var writer = new PdfWriter(ms);
                    var pdf = new PdfDocument(reader, writer);
                    var document = new Document(pdf);

                    PdfFont font = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);
                    PdfFont normalFont = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);

                    var pageSize = pdf.GetFirstPage().GetPageSize();
                    float pageWidth = pageSize.GetWidth();
                    float pageHeight = pageSize.GetHeight();

                    // ================= EXISTING CONTENT =================

                    document.ShowTextAligned(
                        new Paragraph(practitioner.RegistrationNo ?? "")
                        .SetFont(font).SetFontSize(10),
                        320, 452, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    document.ShowTextAligned(
                        new Paragraph((practitioner.Name ?? "").ToUpper())
                        .SetFont(font)
                        .SetFontSize(10),
                        150, 368, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    document.ShowTextAligned(
                        new Paragraph((practitioner.Name ?? "").ToUpper())
                        .SetFont(font)
                        .SetFontSize(11),
                        150, 474, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    document.ShowTextAligned(
                        new Paragraph(qualification?.ToUpper() ?? "")
                        .SetFont(font)
                        .SetFontSize(10),
                        280, 474, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    document.ShowTextAligned(
                        new Paragraph(practitioner.RegistrationDate?.ToString("dd MMM yyyy") ?? "")
                        .SetFont(font)
                        .SetFontSize(8),
                        394, 452, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    document.ShowTextAligned(
                        new Paragraph(DateTime.Now.ToString("dd MMM yyyy"))
                        .SetFont(font)
                        .SetFontSize(11),
                        415, 647, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );
                    document.ShowTextAligned(
                           new Paragraph(referenceNo)
                          .SetFont(font)
                          .SetFontSize(11),
                            147, 647,
                            1,
                           TextAlignment.LEFT,
                              VerticalAlignment.BOTTOM,
                             0
                    );


                    // ================= GENDER =================

                    document.ShowTextAligned(
                        new Paragraph(genderWord)
                        .SetFont(normalFont)
                        .SetFontSize(10),
                        242, 347, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    document.ShowTextAligned(
                        new Paragraph(genderWord)
                        .SetFont(normalFont)
                        .SetFontSize(9),
                        441, 452, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    document.ShowTextAligned(
                        new Paragraph(genderWord)
                        .SetFont(normalFont)
                        .SetFontSize(10),
                        226, 451, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    // ================= COUNCIL (NEW) =================
                    string councilName = council?.CouncilName ?? "";
                    string councilAddress = council?.Address ?? "";

                    // Council Name (Bold)
                    document.ShowTextAligned(
                        new Paragraph(councilName.ToUpper())
                            .SetFont(normalFont)
                            .SetFontSize(10),
                        122, 590,   // adjust if needed
                        1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );
                    string formattedAddress = councilAddress.ToUpper();

                    Div addressDiv = new Div()
                        .SetFixedPosition(122, 545, 180)
                        .Add(new Paragraph(formattedAddress)
                            .SetFont(normalFont)
                            .SetFontSize(10)
                            .SetMultipliedLeading(1.2f));

                    document.Add(addressDiv);

                    // ================= BARCODE =================

                    if (!string.IsNullOrEmpty(practitioner.barcode))
                    {
                        string barcodePath = System.IO.Path.Combine(
                            _environment.WebRootPath,
                            "Upload",
                            "PractitionerPhotos",
                            "1", "2", "2",
                            practitioner.barcode
                        );

                        if (System.IO.File.Exists(barcodePath))
                        {
                            ImageData barcodeData = ImageDataFactory.Create(barcodePath);

                            var barcodeImg = new Image(barcodeData)
                                .ScaleAbsolute(90f, 90f)
                                .SetFixedPosition(110f, 120f);

                            document.Add(barcodeImg);
                        }
                    }

                    document.Close();

                    if (app != null && app.ApplicationStatus == "A")
                    {
                        app.ApplicationStatus = "C";
                        await _context.SaveChangesAsync();
                    }

                    return File(ms.ToArray(), "application/pdf", "Noc-Certificate.pdf");
                }
            }
            else if (payment.PaymentFor == "LED157")
            {
                var data = (from u in _context.Practitioners

                            join a in _context.Address
                                on u.PractitionerID equals a.ClientID

                            join s in _context.StateMaster
                                on a.StateId equals s.StateId

                            join r in _context.RenewalHistory
                                 on u.PractitionerID equals r.PractitionerID

                            // ✅ GET LATEST EDUCATION
                            let edu = _context.EducationInfo
                                .Where(x => x.PractitionerID == u.PractitionerID)
                                .OrderByDescending(x => x.YearOfPassing)
                                .FirstOrDefault()

                            join uni in _context.University
                                on edu.UniversityId equals uni.UniversityId



                            select new
                            {
                                Title = u.Title,
                                Name = u.Name,
                                Gender = u.Gender,

                                RegistrationNo = u.RegistrationNo,
                                RegistrationDate = u.RegistrationDate,

                                DegreeName = edu.EducationName,
                                PassingMonth = edu.MonthOfPassing,
                                PassingYear = edu.YearOfPassing,
                                UniversityName = uni.UniversityName,

                                AddressLine = a.Address1,
                                City = a.City,
                                StateName = s.StateName,
                                Zip = a.Zip,
                                renewaldate = r.RenewalDate,
                                refno = r.RefNo
                            }).FirstOrDefault();

                if (data == null)
                    return NotFound();

                PdfFont normalFont = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);
                PdfFont boldFont = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);


                using (MemoryStream stream = new MemoryStream())
                {

                    PdfWriter writer = new PdfWriter(stream);
                    PdfDocument pdfDoc = new PdfDocument(writer);
                    Document pdf = new Document(pdfDoc);

                    // ✅ FONTS
                    PdfFont normal = PdfFontFactory.CreateFont(StandardFonts.TIMES_ROMAN);
                    PdfFont bold = PdfFontFactory.CreateFont(StandardFonts.TIMES_BOLD);

                    pdf.SetMargins(40, 40, 40, 40);

                    // ✅ HEADER TABLE (CENTERED AS ONE BLOCK)
                    Table headerTable = new Table(new float[] { 1f, 3f });
                    headerTable.SetWidth(320); // 👈 controls total width (important)
                    headerTable.SetHorizontalAlignment(HorizontalAlignment.CENTER);

                    // ✅ LOGO
                    Image logo = new Image(ImageDataFactory.Create("wwwroot\\Upload\\Logo\\1\\2\\2\\GMC-logo.png"))
                        .ScaleToFit(70, 70);

                    headerTable.AddCell(new Cell()
                        .Add(logo)
                        .SetBorder(Border.NO_BORDER)
                        .SetPadding(0)
                        .SetVerticalAlignment(VerticalAlignment.MIDDLE));

                    // ✅ TEXT
                    Cell textCell = new Cell()
                        .SetBorder(Border.NO_BORDER)
                        .SetPadding(0)
                        .SetPaddingLeft(5); // 👈 VERY IMPORTANT (small gap)

                    textCell.Add(new Paragraph("Goa Medical Council")
                        .SetFont(bold)
                        .SetFontSize(20)
                        .SetTextAlignment(TextAlignment.LEFT)); // 👈 LEFT align (important)

                    textCell.Add(new Paragraph("IInd Floor, Faculty Block, G.M.C. Complex,")
                        .SetFont(normal).SetFontSize(10)
                        .SetTextAlignment(TextAlignment.LEFT));

                    textCell.Add(new Paragraph("Bambolim, Goa. PIN 403202")
                        .SetFont(normal).SetFontSize(10)
                        .SetTextAlignment(TextAlignment.LEFT));

                    textCell.Add(new Paragraph("Phone:- 9975208199")
                        .SetFont(normal).SetFontSize(10)
                        .SetTextAlignment(TextAlignment.LEFT));

                    textCell.Add(new Paragraph("Email:- goamedcouncil@rediffmail.com")
                        .SetFont(normal).SetFontSize(10)
                        .SetTextAlignment(TextAlignment.LEFT));

                    headerTable.AddCell(textCell);


                    // ✅ ADD TO PDF
                    pdf.Add(headerTable);

                    pdf.Add(new Paragraph("\n"));

                    LineSeparator line = new LineSeparator(new SolidLine(0.7f));
                    line.SetWidth(UnitValue.CreatePercentValue(80));
                    line.SetHorizontalAlignment(HorizontalAlignment.CENTER);
                    line.SetMarginTop(5);     // space above
                    line.SetMarginBottom(5);

                    pdf.Add(line);

                    pdf.Add(new Paragraph("\n"));

                    // ✅ REF + DATE (SAME ROW)
                    Table refTable = new Table(2).UseAllAvailableWidth();
                    int serial = new Random().Next(1, 1000);  // 1 to 999
                    string serialNo = serial.ToString("D3");  // 001, 045, 999
                    string refNo = $"GMC/ACAD/{DateTime.Now.Year}/{serialNo}";

                    refTable.AddCell(new Cell()
                        .Add(new Paragraph($"Ref. No.: {refNo}")

                        .SetFont(normal).SetFontSize(12))
                        .SetBorder(Border.NO_BORDER));

                    refTable.AddCell(new Cell()
                        .Add(new Paragraph($"Dated : {DateTime.Now:dd-MM-yyyy}")
                        .SetFont(normal).SetFontSize(12)
                        .SetTextAlignment(TextAlignment.RIGHT))
                        .SetBorder(Border.NO_BORDER));

                    pdf.Add(refTable);

                    pdf.Add(new Paragraph("\n"));

                    // ✅ TO ADDRESS.Add(new Paragraph($"Ref. No.: {refNo}")
                    pdf.Add(new Paragraph("To,").SetFont(normal));
                    pdf.Add(new Paragraph($"Dr. {data.Name},").SetFont(normal));
                    pdf.Add(new Paragraph(data.AddressLine + ",").SetFont(normal));
                    pdf.Add(new Paragraph($"{data.City}, {data.StateName}, {data.Zip}")
                        .SetFont(normal));

                    pdf.Add(new Paragraph("\n"));
                    string fullAddress =
                       $"To,\n" +
                       $"Dr. {data.Name},\n" +
                       $"{data.AddressLine},\n" +
                       $"{data.City}, {data.StateName}, {data.Zip}";



                    // ✅ SUBJECT CENTER
                    pdf.Add(new Paragraph(
                        $"Sub:- Renewal of Registration (GMC Reg. No. {data.RegistrationNo})")
                        .SetFont(bold)
                        .SetTextAlignment(TextAlignment.CENTER));

                    pdf.Add(new Paragraph("\nSir/Madam,\n").SetFont(normal));

                    string shortUniversity = data.UniversityName
        .Replace("University", "Univ.")
        .Replace("university", "Univ.");

                    // ✅ Month conversion (handles string/int)
                    int month = Convert.ToInt32(data.PassingMonth);
                    string monthName = new DateTime(1, month, 1).ToString("MMMM");

                    // ✅ Handle nullable date
                    DateTime renewalFrom = data.renewaldate ?? DateTime.Now;
                    DateTime renewalTo = renewalFrom.AddYears(5);

                    string formattedToDate =
                   $"{renewalTo.Day}{GetDaySuffix(renewalTo.Day)} {renewalTo:MMMM}'{renewalTo:yyyy}";





                    // ✅ PARAGRAPH (JUSTIFIED + INDENT)
                    string pronoun = data.Gender == "2" ? "her" : "his";
                    string subjectPronoun = data.Gender == "2" ? "She" : "He";

                    Paragraph paragraph = new Paragraph()
        .SetFont(normal)
        .SetFontSize(12)
        .SetTextAlignment(TextAlignment.JUSTIFIED)
        .SetFirstLineIndent(25)
        .SetMarginTop(5)
        .SetMarginBottom(5)
        .SetMultipliedLeading(1.4f);

                    // Sentence start
                    paragraph.Add("This is to confirm that Dr. ");
                    paragraph.Add(new Text(data.Name).SetFont(bold));

                    paragraph.Add(", ");
                    paragraph.Add(new Text($"{data.DegreeName} ({shortUniversity}) {monthName}, {data.PassingYear}")
                        .SetFont(bold));

                    paragraph.Add(" is registered with the Goa Medical Council and ");
                    paragraph.Add($"{pronoun} Registration No. is ");

                    paragraph.Add(new Text(data.RegistrationNo).SetFont(bold));

                    paragraph.Add(" dated ");
                    paragraph.Add(new Text($"{data.RegistrationDate:dd-MM-yyyy}").SetFont(bold));

                    paragraph.Add(". ");
                    paragraph.Add($"{subjectPronoun} has renewed {pronoun} registration from ");

                    paragraph.Add(new Text($"{renewalFrom:dd-MM-yyyy}").SetFont(bold));

                    paragraph.Add(" to ");
                    paragraph.Add(new Text($"{renewalTo:dd-MM-yyyy}").SetFont(bold));

                    paragraph.Add(" and ");
                    paragraph.Add($"{pronoun} name has been duly continued on the Goa Medical Council Register maintained under the Goa Medical Council Act, 1991 upto ");

                    paragraph.Add(new Text(formattedToDate).SetFont(bold));

                    paragraph.Add(".");

                    pdf.Add(paragraph);
                    pdf.Add(new Paragraph("\n"));

                    // ✅ SIGNATURE RIGHT
                    pdf.Add(new Paragraph("Yours faithfully,\n\n")
                        .SetFont(normal)
                        .SetTextAlignment(TextAlignment.RIGHT));

                    pdf.Add(new Paragraph("(G.A. Keni)\nRegistrar")
                        .SetFont(normal)
                        .SetTextAlignment(TextAlignment.RIGHT));

                    pdf.Close();

                    if (app != null && app.ApplicationStatus == "A")
                    {
                        app.ApplicationStatus = "C";
                        await _context.SaveChangesAsync();
                    }



                    return File(stream.ToArray(), "application/pdf", "Certificate.pdf");

                }
            }


            else if (payment.PaymentFor == "LED10")
            {
                var practitioner = await _context.Practitioners
                    .FirstOrDefaultAsync(p => p.PractitionerID == pid);

                if (practitioner == null)
                    return NotFound("Practitioner not found");

                var education = await _context.EducationInfo
                    .Where(e => e.PractitionerID == pid)
                    .ToListAsync();
                var renewal = await _context.RenewalHistory
            .Where(r => r.PractitionerID == pid && !string.IsNullOrEmpty(r.GoodStationdingRefNo))
                .OrderByDescending(r => r.RenewalID)
             .FirstOrDefaultAsync();

                string qualification = string.Join(", ", education.Select(e => e.Subject));

                string templatePath = System.IO.Path.Combine(_environment.WebRootPath,
                    "Upload", "certificates", "Certificate of Good Standing format.pdf");
                // Get gender word
                string genderWord = practitioner.Gender != null && practitioner.Gender.ToString() == "2" ? "her" : "his";
                string referenceNo = renewal?.GoodStationdingRefNo ?? "";

                using (MemoryStream ms = new MemoryStream())
                {
                    var reader = new PdfReader(templatePath);
                    var writer = new PdfWriter(ms);
                    var pdf = new PdfDocument(reader, writer);
                    var document = new Document(pdf);

                    PdfFont font = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);
                    PdfFont normalFont = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);

                    var page = pdf.GetPage(1);
                    float pageWidth = page.GetPageSize().GetWidth();
                    float pageHeight = page.GetPageSize().GetHeight();


                    document.ShowTextAligned(
                        new Paragraph(practitioner.RegistrationNo ?? "")
                        .SetFont(font).SetFontSize(10),
                        250, 321, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    document.ShowTextAligned(
                        new Paragraph((practitioner.Name ?? "").ToUpper())
                        .SetFont(font)
                        .SetFontSize(10),
                        150, 342, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    document.ShowTextAligned(
                        new Paragraph((practitioner.Name ?? "").ToUpper())
                        .SetFont(font)
                        .SetFontSize(11),
                        150, 240, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    document.ShowTextAligned(
                        new Paragraph(qualification?.ToUpper() ?? "")
                        .SetFont(font)
                        .SetFontSize(10),
                        230, 342, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    document.ShowTextAligned(
                        new Paragraph(practitioner.RegistrationDate?.ToString("dd MMM yyyy") ?? "")
                        .SetFont(font)
                        .SetFontSize(10),
                        314, 320, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    document.ShowTextAligned(
                        new Paragraph(DateTime.Now.ToString("dd MMM yyyy"))
                        .SetFont(font)
                        .SetFontSize(11),
                        415, 570, 1,
                        TextAlignment.LEFT,
                        VerticalAlignment.BOTTOM,
                        0
                    );

                    document.ShowTextAligned(
                      new Paragraph(referenceNo)
                      .SetFont(font)
                      .SetFontSize(11),
                      172, 570, 1,
                      TextAlignment.LEFT,
                      VerticalAlignment.BOTTOM,
                      0
                    );
                    document.ShowTextAligned(
                     new Paragraph(genderWord)
                    .SetFont(normalFont)
                    .SetFontSize(10),
                    175, 218, 1,
                    TextAlignment.LEFT,
                    VerticalAlignment.BOTTOM,
                     0
                   );

                    document.ShowTextAligned(
                     new Paragraph(genderWord)
                    .SetFont(normalFont)
                    .SetFontSize(10),
                    142, 320, 1,
                    TextAlignment.LEFT,
                    VerticalAlignment.BOTTOM,
                     0
                    );

                    document.ShowTextAligned(
                     new Paragraph(genderWord)
                    .SetFont(normalFont)
                    .SetFontSize(10),
                    393, 320, 1,
                    TextAlignment.LEFT,
                    VerticalAlignment.BOTTOM,
                     0
                    );
                    if (!string.IsNullOrEmpty(practitioner.barcode))
                    {
                        string barcodePath = System.IO.Path.Combine(
                            _environment.WebRootPath,
                             "Upload",
                            "PractitionerPhotos",
                            "1", "2", "2",
                            practitioner.barcode
                        );

                        if (System.IO.File.Exists(barcodePath))
                        {
                            ImageData barcodeData = ImageDataFactory.Create(barcodePath);

                            var barcodeImg = new Image(barcodeData)
                                .ScaleAbsolute(90f, 90f)   // adjust size
                                .SetFixedPosition(150f, 70f); // bottom position

                            document.Add(barcodeImg);
                        }
                    }


                    document.Close();
                    if (app != null && app.ApplicationStatus == "A")
                    {
                        app.ApplicationStatus = "C";
                        await _context.SaveChangesAsync();
                    }
                    return File(ms.ToArray(), "application/pdf", "GoodstandingCertificate.pdf");
                }
            }

            else
            {
                return BadRequest("Invalid payment type");


            }
        }

        private string GetMonthName(int month)
        {
            if (month < 1 || month > 12)
                return "Invalid Month";

            return new DateTime(2024, month, 1).ToString("MMMM");
        }


        [AllowAnonymous]
        [HttpGet("GenerateReceipt/{receiptnumber}")]
        public IActionResult GenerateReceipt(string receiptnumber)
        {

            using (MemoryStream stream = new MemoryStream())
            {
                PdfWriter writer = new PdfWriter(stream);
                PdfDocument pdf = new PdfDocument(writer);

                Document document = new Document(pdf);
                document.SetMargins(10, 100, 0, 100);

                PdfFont bold = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);
                PdfFont normal = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);

                // Create table with 2 columns: 1 for logo, 4 for text
                Table headerTable = new Table(2);

                // LOGO CELL (left side)
                string logoPath = System.IO.Path.Combine(_environment.WebRootPath, "Upload", "Logo", "1", "2", "2", "GMC-logo.png");
                Cell logoCell;

                if (System.IO.File.Exists(logoPath))
                {
                    ImageData imageData = ImageDataFactory.Create(logoPath);
                    Image logo = new Image(imageData).ScaleAbsolute(50f, 50f)
                     .SetMarginRight(10);

                    logoCell = new Cell().Add(logo)
                        .SetBorder(Border.NO_BORDER)
                        .SetVerticalAlignment(VerticalAlignment.MIDDLE) // vertically align with text
                        .SetTextAlignment(TextAlignment.CENTER)
                        .SetPaddingRight(20);

                }
                else
                {
                    logoCell = new Cell().SetBorder(Border.NO_BORDER).SetPadding(0);
                }

                headerTable.AddCell(logoCell);

                // TEXT CELL (right of logo, aligned left)
                Cell textCell = new Cell().SetBorder(Border.NO_BORDER)
                    .SetPadding(9)
                    .SetVerticalAlignment(VerticalAlignment.MIDDLE); // vertically center with logo

                textCell.Add(new Paragraph("GOA MEDICAL COUNCIL")
                    .SetFont(bold)
                    .SetFontSize(12)
                    .SetMargin(0)
                    .SetTextAlignment(TextAlignment.CENTER));

                textCell.Add(new Paragraph("IInd Floor, Faculty Block, G.M.C. Complex, Bambolim, Goa - 403202")
                    .SetFont(normal)
                    .SetFontSize(8)
                    .SetMargin(0)
                    .SetTextAlignment(TextAlignment.CENTER));

                textCell.Add(new Paragraph("Email : goamedcouncil@rediffmail.com | Phone : 9975208199")
                    .SetFont(normal)
                    .SetFontSize(8)
                    .SetMargin(0)
                    .SetTextAlignment(TextAlignment.CENTER));

                textCell.Add(new Paragraph("RECEIPT")
                    .SetFont(bold)
                    .SetFontSize(11)
                    .SetMarginTop(2)
                    .SetTextAlignment(TextAlignment.CENTER));

                headerTable.AddCell(textCell);

                // Add header table to document
                document.Add(headerTable);

                //---------------- FETCH PAYMENT DATA ----------------//
                var payment = (from r in _context.RenewalHistory
                               join p in _context.Practitioners
                               on r.PractitionerID equals p.PractitionerID
                               where r.ReceiptNumber == receiptnumber
                               select new
                               {
                                   r.Amount,
                                   r.PaymentFor,
                                   r.ReceiptNumber,
                                   r.ReceiptDate,
                                   p.Name,
                                   p.RegistrationNo,
                                   r.Bank,

                               }).FirstOrDefault();

                if (payment == null)
                    return NotFound("Receipt not found");

                decimal amount = Convert.ToDecimal(payment.Amount);
                string amountInWords = NumberToWords((long)amount) + " only";



                //---------------- RECEIPT INFO ----------------//
                Table info = new Table(new float[] { 3, 3 }).UseAllAvailableWidth();
                info.AddCell(new Cell().Add(new Paragraph("Receipt No : " + payment.ReceiptNumber).SetFont(normal).SetFontSize(9)).SetBorder(Border.NO_BORDER));
                info.AddCell(new Cell().Add(new Paragraph("Date : " + Convert.ToDateTime(payment.ReceiptDate).ToString("dd/MM/yyyy")).SetFont(normal).SetFontSize(9)).SetTextAlignment(TextAlignment.RIGHT).SetBorder(Border.NO_BORDER));
                document.Add(info);

                document.Add(new Paragraph("Received with thanks from : Dr. " + payment.Name).SetFont(normal).SetFontSize(9));
                document.Add(new Paragraph("Rs : " + amount.ToString("0.00") + "   (Rupees : " + amountInWords.ToUpper() + ")").SetFont(normal).SetFontSize(9));
                document.Add(
                          new Paragraph("Drawn on Bank : " + payment.Bank)

                     .SetFont(normal)
                   .SetFontSize(9)
                 );
                //---------------- REGISTRATION + GST ----------------//
                Table reg = new Table(new float[] { 3, 3 }).UseAllAvailableWidth();
                reg.AddCell(new Cell().Add(new Paragraph("Registration No : " + payment.RegistrationNo).SetFont(normal).SetFontSize(9)).SetBorder(Border.NO_BORDER));
                reg.AddCell(new Cell().Add(new Paragraph("GMC GST No : 29AAALK0069K1ZV").SetFont(normal).SetFontSize(9)).SetTextAlignment(TextAlignment.RIGHT).SetBorder(Border.NO_BORDER));
                document.Add(reg);

                //---------------- PARTICULAR TABLE ----------------//
                var ledgers = _context.GroupLedgerMaster.OrderBy(x => x.LedgerID).Take(31).ToList();

                Table table = new Table(new float[] { 4, 1 }).SetWidth(UnitValue.CreatePercentValue(65)).SetHorizontalAlignment(HorizontalAlignment.CENTER);
                table.SetBorder(new SolidBorder(1));

                table.AddHeaderCell(new Cell().Add(new Paragraph("Particulars").SetFont(bold).SetFontSize(9)).SetTextAlignment(TextAlignment.CENTER).SetBorderBottom(new SolidBorder(1)).SetBorderRight(new SolidBorder(1)));
                table.AddHeaderCell(new Cell().Add(new Paragraph("Rs").SetFont(bold).SetFontSize(9)).SetTextAlignment(TextAlignment.CENTER).SetBorderBottom(new SolidBorder(1)));

                decimal total = 0;
                int count = 1;

                foreach (var ledger in ledgers)
                {
                    table.AddCell(new Cell().Add(new Paragraph(count + ". " + ledger.LedgerName).SetFont(normal).SetFontSize(8)).SetBorderRight(new SolidBorder(1)).SetBorderTop(Border.NO_BORDER).SetBorderBottom(Border.NO_BORDER));
                    if (ledger.LedgerID == payment.PaymentFor)
                    {
                        table.AddCell(new Cell().Add(new Paragraph(amount.ToString("0.00")).SetFont(normal).SetFontSize(8)).SetTextAlignment(TextAlignment.RIGHT).SetBorder(Border.NO_BORDER));
                        total += amount;
                    }
                    else
                        table.AddCell(new Cell().Add(new Paragraph("")).SetBorder(Border.NO_BORDER));
                    count++;
                }

                table.AddCell(new Cell().Add(new Paragraph("")).SetBorderTop(new SolidBorder(1)).SetBorderRight(new SolidBorder(1)));
                table.AddCell(new Cell().Add(new Paragraph("")).SetBorderTop(new SolidBorder(1)));

                decimal gst = total * 0.18m;
                table.AddCell(new Cell().Add(new Paragraph("Total Tax (CGST 9% + SGST 9%)").SetFont(normal).SetFontSize(8)).SetBorderRight(new SolidBorder(1)));
                table.AddCell(new Cell().Add(new Paragraph(gst.ToString("0.00")).SetFont(normal).SetFontSize(8)).SetTextAlignment(TextAlignment.RIGHT));

                decimal grand = total + gst;
                table.AddCell(new Cell().Add(new Paragraph("Total Fee Amount (Including GST)").SetFont(bold).SetFontSize(9)).SetBorderRight(new SolidBorder(1)));
                table.AddCell(new Cell().Add(new Paragraph(grand.ToString("0.00")).SetFont(bold).SetFontSize(9)).SetTextAlignment(TextAlignment.RIGHT));

                document.Add(table);

                //---------------- SIGNATURE ----------------//
                Table sign = new Table(new float[] { 3, 3 }).UseAllAvailableWidth().SetMarginTop(40);
                sign.AddCell(new Cell().Add(new Paragraph("Signature of the Applicant").SetFont(normal).SetFontSize(9)).SetBorder(Border.NO_BORDER));
                sign.AddCell(new Cell().Add(new Paragraph("Signature of the Registrar\nGoa Medical Council").SetFont(normal).SetFontSize(9)).SetTextAlignment(TextAlignment.RIGHT).SetBorder(Border.NO_BORDER));
                document.Add(sign);




                document.Close();



                return File(stream.ToArray(), "application/pdf", "GoaMedicalCouncilReceipt.pdf");
            }
        }

        //---------------- HELPER METHOD ----------------//
        private static string NumberToWords(long number)
        {
            if (number == 0) return "zero";
            if (number < 0) return "minus " + NumberToWords(Math.Abs(number));

            string words = "";

            if ((number / 10000000) > 0)
            {
                words += NumberToWords(number / 10000000) + " crore ";
                number %= 10000000;
            }
            if ((number / 100000) > 0)
            {
                words += NumberToWords(number / 100000) + " lakh ";
                number %= 100000;
            }
            if ((number / 1000) > 0)
            {
                words += NumberToWords(number / 1000) + " thousand ";
                number %= 1000;
            }
            if ((number / 100) > 0)
            {
                words += NumberToWords(number / 100) + " hundred ";
                number %= 100;
            }
            if (number > 0)
            {
                if (words != "") words += "and ";
                string[] unitsMap = { "zero","one","two","three","four","five","six","seven","eight","nine","ten",
                                  "eleven","twelve","thirteen","fourteen","fifteen","sixteen",
                                  "seventeen","eighteen","nineteen" };
                string[] tensMap = { "zero", "ten", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety" };

                if (number < 20)
                    words += unitsMap[number];
                else
                {
                    words += tensMap[number / 10];
                    if ((number % 10) > 0) words += "-" + unitsMap[number % 10];
                }

            }

            return words.Trim();

        }


        [AllowAnonymous]
        [HttpGet("GenerateLedgerReport")]
        public async Task<IActionResult> GenerateLedgerReport(
         int? financialYearId,
         string? ledgerId,
         string? fromDate,
         string? toDate)
        {
            try
            {
                using (MemoryStream stream = new MemoryStream())
                {
                    PdfWriter writer = new PdfWriter(stream);
                    PdfDocument pdf = new PdfDocument(writer);
                    Document document = new Document(pdf);

                    document.SetMargins(20, 40, 20, 40);

                    PdfFont bold = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);
                    PdfFont normal = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);

                    // 🔷 FETCH FINANCIAL YEAR
                    var financialYear = await _context.Financial_Year
                        .Where(f => f.YearID == financialYearId)
                        .Select(f => f.FinancialYear)
                        .FirstOrDefaultAsync();

                    string ledgerName = "All Ledgers";

                    if (!string.IsNullOrEmpty(ledgerId))
                    {
                        ledgerName = await _context.GroupLedgerMaster
                            .Where(x => x.LedgerID.ToString() == ledgerId)
                            .Select(x => x.LedgerName)
                            .FirstOrDefaultAsync() ?? "Unknown Ledger";
                    }


                    // 🔷 QUERY
                    var query = _context.RenewalHistory
                        .AsNoTracking()
                        .AsQueryable();

                    DateTime? from = null;
                    DateTime? to = null;

                    if (!string.IsNullOrEmpty(fromDate) &&
                        DateTime.TryParse(fromDate, out var fd))
                    {
                        from = fd.Date;
                    }

                    if (!string.IsNullOrEmpty(toDate) &&
                        DateTime.TryParse(toDate, out var td))
                    {
                        to = td.Date.AddDays(1).AddTicks(-1);
                    }

                    if (from.HasValue)
                    {
                        query = query.Where(r =>
                            (r.ReceiptDate ?? r.TransactionDate) >= from.Value);
                    }

                    if (to.HasValue)
                    {
                        query = query.Where(r =>
                            (r.ReceiptDate ?? r.TransactionDate) <= to.Value);
                    }

                    if (!string.IsNullOrEmpty(ledgerId))
                    {
                        query = query.Where(r => r.PaymentFor == ledgerId);
                    }

                    // 🔷 FETCH TRANSACTIONS
                    var transactions = await query
                        .OrderBy(r => r.ReceiptDate ?? r.TransactionDate)
                        .Select(r => new
                        {
                            Date = r.ReceiptDate ?? r.TransactionDate,
                            GroupReceiptNumber = r.ReceiptNumber,
                            ReceiptNumber = r.ReceiptNumber,
                            Amount = r.Amount,
                            ledgerName = r.PaymentFor
                        })
                        .ToListAsync();

                    // 🔷 HEADER TABLE
                    Table headerTable = new Table(
                        UnitValue.CreatePercentArray(new float[] { 1, 4 }))
                        .UseAllAvailableWidth();

                    string logoPath = System.IO.Path.Combine(
                        _environment.WebRootPath,
                        "Upload",
                        "Logo",
                        "1",
                        "2",
                        "2",
                        "GMC-logo.png");

                    Cell logoCell;

                    if (System.IO.File.Exists(logoPath))
                    {
                        ImageData imageData = ImageDataFactory.Create(logoPath);

                        Image logo = new Image(imageData)
                            .ScaleAbsolute(50f, 50f)
                            .SetHorizontalAlignment(HorizontalAlignment.CENTER);

                        logoCell = new Cell()
                            .Add(logo)
                            .SetBorder(Border.NO_BORDER)
                            .SetVerticalAlignment(VerticalAlignment.MIDDLE);
                    }
                    else
                    {
                        logoCell = new Cell()
                            .SetBorder(Border.NO_BORDER);
                    }

                    headerTable.AddCell(logoCell);

                    // 🔷 HEADER TEXT
                    Cell textCell = new Cell()
                        .SetBorder(Border.NO_BORDER)
                        .SetVerticalAlignment(VerticalAlignment.MIDDLE);

                    textCell.Add(new Paragraph("GOA MEDICAL COUNCIL")
                        .SetFont(bold)
                        .SetFontSize(13)
                        .SetTextAlignment(TextAlignment.CENTER));

                    textCell.Add(new Paragraph(
                        "IInd Floor, Faculty Block, G.M.C. Complex, Bambolim, Goa - 403202")
                        .SetFont(normal)
                        .SetFontSize(10)
                        .SetTextAlignment(TextAlignment.CENTER));

                    textCell.Add(new Paragraph(
                        "Email : goamedcouncil@rediffmail.com | Phone : 9975208199")
                        .SetFont(normal)
                        .SetFontSize(10)
                        .SetTextAlignment(TextAlignment.CENTER));

                    headerTable.AddCell(textCell);

                    document.Add(headerTable);

                    // 🔷 TITLE
                    document.Add(new Paragraph($"Ledger Report : {ledgerName}")
     .SetFont(bold)
     .SetFontSize(11)
     .SetFontColor(ColorConstants.BLUE)
     .SetTextAlignment(TextAlignment.CENTER)
     .SetMarginTop(5));
                    // 🔷 SUB TITLE
                    document.Add(new Paragraph(
                        $"GMC Cash book, Ledger Report for Financial Year {financialYear} and The Period From: {fromDate} To {toDate}")
                        .SetTextAlignment(TextAlignment.CENTER)
                        .SetFont(normal)
                        .SetFontSize(9)
                        .SetMarginBottom(10));

                    // 🔷 TABLE
                    Table table = new Table(
                        UnitValue.CreatePercentArray(new float[] { 1, 2, 2, 1 }))
                        .UseAllAvailableWidth();

                    table.SetBorder(Border.NO_BORDER);

                    // 🔷 HEADER ROW
                    string[] headers =
                    {
                "Date",
                "Group Receipt Number",
                "Receipt Number",
                "Amount"
            };

                    foreach (var h in headers)
                    {
                        table.AddHeaderCell(new Cell()
                            .Add(new Paragraph(h).SetFont(bold))
                            .SetTextAlignment(TextAlignment.CENTER)
                            .SetBorderTop(new SolidBorder(1))
                            .SetBorderBottom(new SolidBorder(1))
                            .SetBorderLeft(Border.NO_BORDER)
                            .SetBorderRight(Border.NO_BORDER));
                    }

                    // 🔷 TOTAL VARIABLE
                    decimal grandTotal = 0;

                    // 🔷 DATA ROWS
                    foreach (var item in transactions)
                    {
                        decimal amount = 0;

                        if (!string.IsNullOrEmpty(item.Amount))
                        {
                            decimal.TryParse(item.Amount, out amount);
                        }

                        grandTotal += amount;

                        // DATE
                        table.AddCell(new Cell()
                            .Add(new Paragraph(
                                item.Date?.ToString("dd/MM/yyyy")))
                            .SetTextAlignment(TextAlignment.CENTER)
                            .SetBorder(Border.NO_BORDER));

                        // GROUP RECEIPT NUMBER
                        table.AddCell(new Cell()
                            .Add(new Paragraph(item.GroupReceiptNumber))
                            .SetTextAlignment(TextAlignment.CENTER)
                            .SetBorder(Border.NO_BORDER));

                        // RECEIPT NUMBER
                        table.AddCell(new Cell()
                            .Add(new Paragraph(item.ReceiptNumber))
                            .SetTextAlignment(TextAlignment.CENTER)
                            .SetBorder(Border.NO_BORDER));

                        // AMOUNT
                        table.AddCell(new Cell()
                            .Add(new Paragraph(amount.ToString("N2")))
                            .SetTextAlignment(TextAlignment.RIGHT)
                            .SetBorder(Border.NO_BORDER));
                    }

                    // 🔷 TOTAL ROW
                    table.AddCell(new Cell(1, 3)
                        .Add(new Paragraph("Total Amount")
                        .SetFont(bold))
                        .SetTextAlignment(TextAlignment.RIGHT)
                        .SetBorderTop(new SolidBorder(1))
                        .SetBorderBottom(new SolidBorder(1))
                        .SetBorderLeft(Border.NO_BORDER)
                        .SetBorderRight(Border.NO_BORDER));

                    table.AddCell(new Cell()
                        .Add(new Paragraph(grandTotal.ToString("N2"))
                        .SetFont(bold))
                        .SetTextAlignment(TextAlignment.RIGHT)
                        .SetBorderTop(new SolidBorder(1))
                        .SetBorderBottom(new SolidBorder(1))
                        .SetBorderLeft(Border.NO_BORDER)
                        .SetBorderRight(Border.NO_BORDER));

                    document.Add(table);

                    document.Close();

                    return File(
                        stream.ToArray(),
                        "application/pdf",
                        "LedgerReport.pdf");
                }
            }
            catch (Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }

        //get daybook report generation
        [AllowAnonymous]
        [HttpGet("GenerateDaybookReport")]
        public async Task<IActionResult> GenerateDaybookReport(
     int? financialYearId,
     string? ledgerId,
     string? fromDate,
     string? toDate)
        {
            try
            {
                using (MemoryStream stream = new MemoryStream())
                {
                    PdfWriter writer = new PdfWriter(stream);
                    PdfDocument pdf = new PdfDocument(writer);
                    Document document = new Document(pdf);

                    document.SetMargins(20, 40, 20, 40);

                    PdfFont bold = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);
                    PdfFont normal = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);

                    // 🔷 FETCH FINANCIAL YEAR
                    var financialYear = await _context.FinancialYearMaster
                        .Where(f => f.FinYearrId == financialYearId)
                        .Select(f => f.FinancialYear)
                        .FirstOrDefaultAsync();

                    // 🔷 FETCH LEDGER NAME
                    string ledgerName = "All Ledgers";

                    if (!string.IsNullOrEmpty(ledgerId))
                    {
                        ledgerName = await _context.GroupLedgerMaster
                            .Where(x => x.LedgerID.ToString() == ledgerId)
                            .Select(x => x.LedgerName)
                            .FirstOrDefaultAsync() ?? "Unknown Ledger";
                    }
                    // 🔷 QUERY
                    var query = _context.RenewalHistory
                        .AsNoTracking()
                        .AsQueryable();

                    DateTime? from = null;
                    DateTime? to = null;

                    if (!string.IsNullOrEmpty(fromDate) &&
                        DateTime.TryParse(fromDate, out var fd))
                    {
                        from = fd.Date;
                    }

                    if (!string.IsNullOrEmpty(toDate) &&
                        DateTime.TryParse(toDate, out var td))
                    {
                        to = td.Date.AddDays(1).AddTicks(-1);
                    }

                    if (from.HasValue)
                    {
                        query = query.Where(r =>
                            (r.ReceiptDate ?? r.TransactionDate) >= from.Value);
                    }

                    if (to.HasValue)
                    {
                        query = query.Where(r =>
                            (r.ReceiptDate ?? r.TransactionDate) <= to.Value);
                    }

                    if (!string.IsNullOrWhiteSpace(ledgerId))
                    {
                        ledgerId = ledgerId.Trim();

                        query = query.Where(r =>
                            r.PaymentFor != null &&
                            r.PaymentFor.Trim() == ledgerId);
                    }

                    // 🔷 FETCH TRANSACTIONS
                    var transactions = await query
                        .OrderBy(r => r.ReceiptDate ?? r.TransactionDate)
                        .Select(r => new
                        {
                            Date = r.ReceiptDate ?? r.TransactionDate,
                            GroupReceiptNumber = r.ReceiptNumber,
                            ReceiptNumber = r.ReceiptNumber,
                            Amount = r.Amount,
                            ledgerame = r.PaymentFor
                        })
                        .ToListAsync();

                    // 🔷 HEADER TABLE
                    Table headerTable = new Table(
                        UnitValue.CreatePercentArray(new float[] { 1, 4 }))
                        .UseAllAvailableWidth();

                    string logoPath = System.IO.Path.Combine(
                        _environment.WebRootPath,
                        "Upload",
                        "Logo",
                        "1",
                        "2",
                        "2",
                        "GMC-logo.png");

                    Cell logoCell;

                    if (System.IO.File.Exists(logoPath))
                    {
                        ImageData imageData = ImageDataFactory.Create(logoPath);

                        Image logo = new Image(imageData)
                            .ScaleAbsolute(50f, 50f)
                            .SetHorizontalAlignment(HorizontalAlignment.CENTER);

                        logoCell = new Cell()
                            .Add(logo)
                            .SetBorder(Border.NO_BORDER)
                            .SetVerticalAlignment(VerticalAlignment.MIDDLE);
                    }
                    else
                    {
                        logoCell = new Cell()
                            .SetBorder(Border.NO_BORDER);
                    }

                    headerTable.AddCell(logoCell);

                    // 🔷 HEADER TEXT
                    Cell textCell = new Cell()
                        .SetBorder(Border.NO_BORDER)
                        .SetVerticalAlignment(VerticalAlignment.MIDDLE);

                    textCell.Add(new Paragraph("GOA MEDICAL COUNCIL")
                        .SetFont(bold)
                        .SetFontSize(13)
                        .SetTextAlignment(TextAlignment.CENTER));

                    textCell.Add(new Paragraph(
                        "IInd Floor, Faculty Block, G.M.C. Complex, Bambolim, Goa - 403202")
                        .SetFont(normal)
                        .SetFontSize(10)
                        .SetTextAlignment(TextAlignment.CENTER));

                    textCell.Add(new Paragraph(
                        "Email : goamedcouncil@rediffmail.com | Phone : 9975208199")
                        .SetFont(normal)
                        .SetFontSize(10)
                        .SetTextAlignment(TextAlignment.CENTER));

                    headerTable.AddCell(textCell);

                    document.Add(headerTable);

                    // 🔷 TITLE
                    document.Add(new Paragraph("DayBook Report : {ledgerName}")
                        .SetFont(bold)
                        .SetFontSize(11)
                        .SetFontColor(ColorConstants.BLUE)
                        .SetTextAlignment(TextAlignment.CENTER)
                        .SetMarginTop(5));

                    // 🔷 SUB TITLE
                    document.Add(new Paragraph(
                        $"GMC Cash book, Ledger Report for Financial Year {financialYear} and The Period From: {fromDate} To {toDate}")
                        .SetTextAlignment(TextAlignment.CENTER)
                        .SetFont(normal)
                        .SetFontSize(9)
                        .SetMarginBottom(10));

                    // 🔷 TABLE
                    Table table = new Table(
                        UnitValue.CreatePercentArray(new float[] { 1, 2, 2, 1 }))
                        .UseAllAvailableWidth();

                    table.SetBorder(Border.NO_BORDER);

                    // 🔷 HEADER ROW
                    string[] headers =
                    {
                "Date",
                "Group Receipt Number",
                "Receipt Number",
                "Amount"
            };

                    foreach (var h in headers)
                    {
                        table.AddHeaderCell(new Cell()
                            .Add(new Paragraph(h).SetFont(bold))
                            .SetTextAlignment(TextAlignment.CENTER)
                            .SetBorderTop(new SolidBorder(1))
                            .SetBorderBottom(new SolidBorder(1))
                            .SetBorderLeft(Border.NO_BORDER)
                            .SetBorderRight(Border.NO_BORDER));
                    }

                    // 🔷 TOTAL VARIABLE
                    decimal grandTotal = 0;

                    // 🔷 DATA ROWS
                    foreach (var item in transactions)
                    {
                        decimal amount = 0;

                        if (!string.IsNullOrEmpty(item.Amount))
                        {
                            decimal.TryParse(item.Amount, out amount);
                        }

                        grandTotal += amount;

                        // DATE
                        table.AddCell(new Cell()
                            .Add(new Paragraph(
                                item.Date?.ToString("dd/MM/yyyy")))
                            .SetTextAlignment(TextAlignment.CENTER)
                            .SetBorder(Border.NO_BORDER));

                        // GROUP RECEIPT NUMBER
                        table.AddCell(new Cell()
                            .Add(new Paragraph(item.GroupReceiptNumber))
                            .SetTextAlignment(TextAlignment.CENTER)
                            .SetBorder(Border.NO_BORDER));

                        // RECEIPT NUMBER
                        table.AddCell(new Cell()
                            .Add(new Paragraph(item.ReceiptNumber))
                            .SetTextAlignment(TextAlignment.CENTER)
                            .SetBorder(Border.NO_BORDER));

                        // AMOUNT
                        table.AddCell(new Cell()
                            .Add(new Paragraph(amount.ToString("N2")))
                            .SetTextAlignment(TextAlignment.RIGHT)
                            .SetBorder(Border.NO_BORDER));
                    }

                    // 🔷 TOTAL ROW
                    table.AddCell(new Cell(1, 3)
                        .Add(new Paragraph("Total Amount")
                        .SetFont(bold))
                        .SetTextAlignment(TextAlignment.RIGHT)
                        .SetBorderTop(new SolidBorder(1))
                        .SetBorderBottom(new SolidBorder(1))
                        .SetBorderLeft(Border.NO_BORDER)
                        .SetBorderRight(Border.NO_BORDER));

                    table.AddCell(new Cell()
                        .Add(new Paragraph(grandTotal.ToString("N2"))
                        .SetFont(bold))
                        .SetTextAlignment(TextAlignment.RIGHT)
                        .SetBorderTop(new SolidBorder(1))
                        .SetBorderBottom(new SolidBorder(1))
                        .SetBorderLeft(Border.NO_BORDER)
                        .SetBorderRight(Border.NO_BORDER));

                    document.Add(table);

                    document.Close();

                    return File(
                        stream.ToArray(),
                        "application/pdf",
                        "DaybookReport.pdf");
                }
            }
            catch (Exception ex)
            {
                return BadRequest(ex.Message);
            }
        }
        [AllowAnonymous]

        [HttpGet("GeneraterenewalReport")]
        public async Task<IActionResult> GeneraterenewalReport(
          int? financialYearId,
         string? ledgerId,
          string? fromDate,
          string? toDate)
        {
            try
            {
                using (MemoryStream stream = new MemoryStream())
                {
                    PdfWriter writer = new PdfWriter(stream);
                    PdfDocument pdf = new PdfDocument(writer);
                    Document document = new Document(pdf);
                    document.SetMargins(20, 40, 20, 40);

                    PdfFont bold = PdfFontFactory.CreateFont(StandardFonts.HELVETICA_BOLD);
                    PdfFont normal = PdfFontFactory.CreateFont(StandardFonts.HELVETICA);

                    // 🔷 Financial Year
                    var financialYear = await _context.FinancialYearMaster
                        .Where(f => f.FinYearrId == financialYearId)
                        .Select(f => f.FinancialYear)
                        .FirstOrDefaultAsync();

                    var query = _context.RenewalHistory.AsNoTracking().AsQueryable();

                    // 🔥 Date Filter
                    DateTime? from = null;
                    DateTime? to = null;

                    if (!string.IsNullOrEmpty(fromDate) && DateTime.TryParse(fromDate, out var fd))
                        from = fd.Date;

                    if (!string.IsNullOrEmpty(toDate) && DateTime.TryParse(toDate, out var td))
                        to = td.Date.AddDays(1).AddTicks(-1);

                    if (from.HasValue)
                        query = query.Where(r => (r.ReceiptDate ?? r.TransactionDate) >= from.Value);

                    if (to.HasValue)
                        query = query.Where(r => (r.ReceiptDate ?? r.TransactionDate) <= to.Value);

                    if (!string.IsNullOrEmpty(ledgerId))
                        query = query.Where(r => r.PaymentFor == ledgerId);

                    // 🔥 JOIN DATA
                    var transactions = await (
                        from r in query

                        join p in _context.Practitioners
                            on r.PractitionerID equals p.PractitionerID into pr
                        from p in pr.DefaultIfEmpty()

                        join u in _context.Users
                            on p.PractitionerID equals u.userId into ur
                        from u in ur.DefaultIfEmpty()

                        join f in _context.FeesReceipt
                            on r.ReceiptNumber equals f.ReceiptNumber into fr
                        from f in fr.DefaultIfEmpty()



                        orderby (r.ReceiptDate ?? r.TransactionDate)

                        select new
                        {
                            RegNo = p != null ? p.RegistrationNo ?? "" : "",
                            Name = u != null ? u.Name ?? "" : "",

                            Date = r.ReceiptDate ?? r.TransactionDate,
                            GroupReceiptNumber = r.ReceiptNumber ?? "",
                            ReceiptNumber = r.ReceiptNumber ?? "",

                            Amount = r.Amount,
                            Remitted = f != null ? (f.Remited_NotRemited ?? "No") : "No",
                            RemittedDate = f != null ? f.Remitted_Date : (DateTime?)null,
                            Narration = f != null ? f.Remarks ?? "" : ""
                        }
                    ).ToListAsync();

                    // 🔷 HEADER TABLE (LOGO + TEXT)
                    Table headerTable = new Table(UnitValue.CreatePercentArray(new float[] { 1, 4 }))
                        .UseAllAvailableWidth();

                    string logoPath = System.IO.Path.Combine(_environment.WebRootPath, "Upload", "Logo", "1", "2", "2", "GMC-logo.png");

                    Cell logoCell;

                    if (System.IO.File.Exists(logoPath))
                    {
                        ImageData imageData = ImageDataFactory.Create(logoPath);
                        Image logo = new Image(imageData)
                            .ScaleAbsolute(50f, 50f)
                            .SetHorizontalAlignment(HorizontalAlignment.CENTER);

                        logoCell = new Cell()
                            .Add(logo)
                            .SetBorder(Border.NO_BORDER)
                            .SetVerticalAlignment(VerticalAlignment.MIDDLE);
                    }
                    else
                    {
                        logoCell = new Cell().SetBorder(Border.NO_BORDER);
                    }

                    headerTable.AddCell(logoCell);

                    Cell textCell = new Cell()
                        .SetBorder(Border.NO_BORDER)
                        .SetVerticalAlignment(VerticalAlignment.MIDDLE);

                    textCell.Add(new Paragraph("GOA MEDICAL COUNCIL")
                        .SetFont(bold)
                        .SetFontSize(13)
                        .SetTextAlignment(TextAlignment.CENTER));

                    textCell.Add(new Paragraph("IInd Floor, Faculty Block, G.M.C. Complex, Bambolim, Goa - 403202")
                        .SetFont(normal)
                        .SetFontSize(10)
                        .SetTextAlignment(TextAlignment.CENTER));

                    textCell.Add(new Paragraph("Email : goamedcouncil@rediffmail.com | Phone : 9975208199")
                        .SetFont(normal)
                        .SetFontSize(10)
                        .SetTextAlignment(TextAlignment.CENTER));

                    headerTable.AddCell(textCell);

                    document.Add(headerTable);

                    // 🔷 TITLE
                    document.Add(new Paragraph("Renewal Report")
                        .SetFont(bold)
                        .SetFontSize(11)
                        .SetFontColor(ColorConstants.BLUE)
                        .SetTextAlignment(TextAlignment.CENTER)
                        .SetMarginTop(5));

                    // 🔷 SUBTITLE
                    document.Add(new Paragraph(
                        $"GMC Cash book, Ledger Report for Financial Year {financialYear ?? ""} and The Period From: {fromDate} To {toDate}")
                        .SetTextAlignment(TextAlignment.CENTER)
                        .SetFont(normal)
                        .SetFontSize(9)
                        .SetMarginBottom(10));

                    // 🔷 TABLE
                    Table table = new Table(UnitValue.CreatePercentArray(new float[] { 1, 2, 2, 2, 2, 1, 1, 2, 2 }))
                        .UseAllAvailableWidth();

                    table.SetBorder(Border.NO_BORDER);

                    string[] headers =
                    {
                 "Reg No",
                 "Name",
                 "Date",
                 "Group Receipt Number",
                 "Receipt Number",
                "Amount",
                "Remitted",
                "Remitted Date",
                "Narration"
                   };

                    foreach (var h in headers)
                    {
                        table.AddHeaderCell(new Cell()
                            .Add(new Paragraph(h).SetFont(bold))
                            .SetTextAlignment(TextAlignment.CENTER)
                            .SetBorderTop(new SolidBorder(1))
                            .SetBorderBottom(new SolidBorder(1))
                            .SetBorderLeft(Border.NO_BORDER)
                            .SetBorderRight(Border.NO_BORDER));
                    }

                    // 🔷 DATA
                    foreach (var item in transactions)
                    {
                        table.AddCell(new Cell().Add(new Paragraph(item.RegNo))
                            .SetTextAlignment(TextAlignment.CENTER).SetBorder(Border.NO_BORDER));

                        table.AddCell(new Cell().Add(new Paragraph(item.Name))
                            .SetTextAlignment(TextAlignment.LEFT).SetBorder(Border.NO_BORDER));

                        table.AddCell(new Cell().Add(new Paragraph(item.Date?.ToString("dd/MM/yyyy") ?? ""))
                            .SetTextAlignment(TextAlignment.CENTER).SetBorder(Border.NO_BORDER));

                        table.AddCell(new Cell().Add(new Paragraph(item.GroupReceiptNumber))
                            .SetTextAlignment(TextAlignment.CENTER).SetBorder(Border.NO_BORDER));

                        table.AddCell(new Cell().Add(new Paragraph(item.ReceiptNumber))
                            .SetTextAlignment(TextAlignment.CENTER).SetBorder(Border.NO_BORDER));

                        table.AddCell(new Cell().Add(new Paragraph(item.Amount != null ? item.Amount.ToString() : ""))
                            .SetTextAlignment(TextAlignment.RIGHT).SetBorder(Border.NO_BORDER));

                        table.AddCell(new Cell().Add(new Paragraph(item.Remitted))
                            .SetTextAlignment(TextAlignment.CENTER).SetBorder(Border.NO_BORDER));

                        table.AddCell(new Cell().Add(new Paragraph(item.RemittedDate?.ToString("dd/MM/yyyy") ?? ""))
                            .SetTextAlignment(TextAlignment.CENTER).SetBorder(Border.NO_BORDER));

                        table.AddCell(new Cell().Add(new Paragraph(item.Narration))
                            .SetTextAlignment(TextAlignment.LEFT).SetBorder(Border.NO_BORDER));
                    }

                    document.Add(table);
                    document.Close();

                    return File(stream.ToArray(), "application/pdf", "renewalReport.pdf");
                }
            }
            catch (Exception ex)
            {
                return BadRequest(ex.ToString());
            }
        }

        private string GetDaySuffix(int day)
        {
            if (day >= 11 && day <= 13) return "th";

            return (day % 10) switch
            {
                1 => "st",
                2 => "nd",
                3 => "rd",
                _ => "th"
            };
        }

      


        //renewal certificate
        [AllowAnonymous]
        [HttpGet("generate-renewal/{PractitionerID}")]
        public IActionResult GenerateRenewal(string PractitionerID)
        {
            var data = (from p in _context.Practitioners
                        join a in _context.Address on p.PractitionerID equals a.ClientID
                        join s in _context.StateMaster on a.StateId equals s.StateId
                        join r in _context.RenewalHistory on p.PractitionerID equals r.PractitionerID
                        where p.PractitionerID == PractitionerID
                        orderby r.RenewalDate descending
                        select new
                        {
                            p.Name,
                            p.Gender,
                            p.RegistrationNo,
                            r.RenewalDate,
                            p.barcode,
                            p.photo,
                            AddressLine1 = a.Address1,
                            AddressLine2 = a.Address2,
                            a.City,
                            StateName = s.StateName,
                            a.Zip
                        }).FirstOrDefault();

            if (data == null)
                return NotFound();

            string today = DateTime.Now.ToString("yyyyMMdd");
            string renewalNo = $"{today}01";

            using (MemoryStream ms = new MemoryStream())
            {
                PdfWriter writer = new PdfWriter(ms);
                PdfDocument pdf = new PdfDocument(writer);
                Document document = new Document(pdf);

                document.SetMargins(20, 20, 20, 20);

                PdfFont normal = PdfFontFactory.CreateFont(StandardFonts.TIMES_ROMAN);
                PdfFont bold = PdfFontFactory.CreateFont(StandardFonts.TIMES_BOLD);

                // ================= OUTER BORDER (THIN) =================
                Table outer = new Table(1).UseAllAvailableWidth();
                outer.SetBorder(new SolidBorder(0.7f)); // thinner border

                Cell main = new Cell().SetBorder(Border.NO_BORDER).SetPadding(10);

                // ================= HEADER ROW =================
                Table header = new Table(new float[] { 1, 2, 1 }).UseAllAvailableWidth();

                // LEFT - BARCODE
                Cell left = new Cell().SetBorder(Border.NO_BORDER).SetTextAlignment(TextAlignment.LEFT);
                if (!string.IsNullOrEmpty(data.barcode))
                {
                    string barcodePath = System.IO.Path.Combine(_environment.WebRootPath,
                        "Upload", "PractitionerPhotos", "1", "2", "2", "P20260328163301649232_barcode.png");

                    if (System.IO.File.Exists(barcodePath))
                    {
                        left.Add(new Image(ImageDataFactory.Create(barcodePath))
                            .ScaleToFit(65, 65));
                    }
                }
                header.AddCell(left);

                // CENTER - LOGO
                Cell center = new Cell().SetBorder(Border.NO_BORDER).SetTextAlignment(TextAlignment.CENTER);

                string logoPath = System.IO.Path.Combine(_environment.WebRootPath,
                    "Upload", "Logo", "1", "2", "2", "GMC-logo.png");

                if (System.IO.File.Exists(logoPath))
                {
                    center.Add(new Image(ImageDataFactory.Create(logoPath))
                        .ScaleToFit(60, 60)
                        .SetHorizontalAlignment(HorizontalAlignment.CENTER));
                }
                header.AddCell(center);

                // RIGHT - PHOTO (STRICT RIGHT ALIGN)
                Cell right = new Cell().SetBorder(Border.NO_BORDER)
                    .SetTextAlignment(TextAlignment.RIGHT);

                if (!string.IsNullOrEmpty(data.photo))
                {
                    string photoPath = System.IO.Path.Combine(_environment.WebRootPath,
                        "Upload", "PractitionerPhotos", "1", "2", "2", data.photo);

                    if (System.IO.File.Exists(photoPath))
                    {
                        right.Add(new Image(ImageDataFactory.Create(photoPath))
                            .ScaleToFit(65, 65)
                            .SetHorizontalAlignment(HorizontalAlignment.RIGHT));
                    }
                }
                header.AddCell(right);

                main.Add(header);

                // ================= COUNCIL NAME =================
                main.Add(new Paragraph("GOA MEDICAL COUNCIL, PANAJI")
                    .SetFont(bold)
                    .SetFontSize(20)
                    .SetTextAlignment(TextAlignment.CENTER)
                    .SetMarginTop(5));

                main.Add(new Paragraph("(Established by Goa Government under Goa Medical Council Act, 1991)")
                    .SetFont(bold)
                    .SetFontSize(9)
                    .SetTextAlignment(TextAlignment.CENTER)
                    .SetMarginBottom(5));

                // ================= ADDRESS + CONTACT (VERTICAL LINE ONLY) =================


                // ===== OUTER TABLE (CENTERED) =====
                Table addrTable = new Table(1)
                    .UseAllAvailableWidth()
                    .SetTextAlignment(TextAlignment.CENTER);

                // ===== INNER TABLE (3 columns: Address | Line | Contact) =====
                Table inner = new Table(new float[] { 45, 2, 45 });
                inner.SetHorizontalAlignment(HorizontalAlignment.CENTER);

                // ===== ADDRESS CELL =====
                Cell addressCell = new Cell()
                    .SetBorder(Border.NO_BORDER)
                    .SetTextAlignment(TextAlignment.RIGHT)   // 🔥 align towards center
                    .SetPaddingRight(10);                    // small gap from line

                addressCell.Add(new Paragraph()
                    .SetFont(normal)
                    .SetFontSize(8)
                    .SetTextAlignment(TextAlignment.LEFT)    // text starts same point
                    .SetMultipliedLeading(1.1f)
                    .Add("Address Details:\n")
                    .Add("IInd Floor, Faculty Block,\n")
                    .Add("G.M.C Complex, Bambolim,\n")
                    .Add("Goa - 403202"));

                inner.AddCell(addressCell);

                // ===== VERTICAL LINE (SEPARATE COLUMN) =====
                Cell lineCell = new
                    Cell()
                    .SetBorderLeft(new SolidBorder(1f))  // 🔥 ONLY LINE
                    .SetBorderRight(Border.NO_BORDER)
                    .SetBorderTop(Border.NO_BORDER)
                    .SetBorderBottom(Border.NO_BORDER)
                    .SetHeight(30); // adjust height

                inner.AddCell(lineCell);

                // ===== CONTACT CELL =====
                Cell contactCell = new Cell()
                    .SetBorder(Border.NO_BORDER)
                    .SetTextAlignment(TextAlignment.LEFT)  // 🔥 align towards center
                    .SetPaddingLeft(10);                   // small gap from line

                contactCell.Add(new Paragraph(
                    "Contact Details:\nPhone: 9975208199\nEmail: goamedcouncil@rediffmail.com")
                   .SetFont(normal)
                    .SetFontSize(8)
                    .SetMultipliedLeading(1.1f));

                inner.AddCell(contactCell);

                // ===== ADD TO MAIN =====
                addrTable.AddCell(new Cell()
                    .SetBorder(Border.NO_BORDER)
                    .Add(inner));

                main.Add(addrTable);
                main.Add(new LineSeparator(new SolidLine(1f))   // thickness
                                                                // space above line
.SetMarginBottom(8)  // space below line
);
                // ================= NO + DATE =================
                Table refTable = new Table(new float[] { 1, 1 }).UseAllAvailableWidth();

                refTable.AddCell(
                  new Cell()
                     .Add(new Paragraph($"No : GMC/RENEW/{renewalNo}")
                    .SetFont(normal)
                    .SetFontSize(9))
                     .SetBorder(Border.NO_BORDER)
                );

                refTable.SetMarginBottom(9);

                refTable.AddCell(new Cell()
                    .Add(new Paragraph($"Date : {data.RenewalDate:dd/MM/yyyy}")
                    .SetFont(normal).SetFontSize(10)
                    .SetTextAlignment(TextAlignment.RIGHT))
                    .SetBorder(Border.NO_BORDER));

                main.Add(refTable);

                // ================= TO =================
                main.Add(new Paragraph("To,").SetFont(bold).SetFontSize(11));
                main.Add(new Paragraph($"Dr. {data.Name}")
                    .SetFont(bold).SetFontSize(12));


                // ================= TO ADDRESS (FIXED POSITION) =================
                string fullAddress =

                    $"{data.AddressLine1},\n" +
                     $"{data.AddressLine2},\n" +
                    $"{data.City}, {data.StateName}, {data.Zip}";





                main.Add(new Paragraph(fullAddress)
                    .SetFont(bold).SetFontSize(10));





                // ================= SUB + REF (CENTERED & SPACED) =================

                main.Add(new Paragraph($"Sub : Renewal of Registration No : {renewalNo}")
                    .SetFont(bold)
                    .SetFontSize(12)
                    .SetTextAlignment(TextAlignment.CENTER)
                    .SetMarginTop(10));

                main.Add(new Paragraph($"Ref : Your Application date : {data.RenewalDate:dd/MM/yyyy}")
                    .SetFont(bold)
                    .SetFontSize(12)
                    .SetTextAlignment(TextAlignment.CENTER)
                    .SetMarginBottom(10));

                // ================= BODY =================
                main.Add(new Paragraph("Sir/Madam,").SetFont(bold)
                    .SetMarginBottom(10)
                    .SetFontSize(12));

                DateTime renewalTo = (data.RenewalDate ?? DateTime.Now).AddYears(5);

                main.Add(new Paragraph(
                    $"I have to inform you that your name has been continued up to {renewalTo:dd MMM yyyy} on the medical register of this Council, maintained under the provision of Goa Medical Council Act, 1991.")
                    .SetFont(bold)
                    .SetFontSize(12)
                    .SetTextAlignment(TextAlignment.JUSTIFIED)
                    .SetFirstLineIndent(20)
                     .SetMarginBottom(10)
                    .SetMultipliedLeading(1.4f));

                main.Add(new Paragraph(
                    "It is stated that the Medical Practitioners registered with this Council can approach this Council six months in advance before expiry for next renewal of registration.")
                    .SetFont(bold)
                    .SetFontSize(12)
                    .SetTextAlignment(TextAlignment.JUSTIFIED)
                    .SetFirstLineIndent(20)
                     .SetMarginBottom(10)
                    .SetMultipliedLeading(1.4f));

                // ================= SIGN =================
                main.Add(new Paragraph("\nSignature Valid\nRegistrar\nGoa Medical Council")
                    .SetTextAlignment(TextAlignment.RIGHT)
                    .SetFont(bold)
                    .SetFontSize(8));

                outer.AddCell(main);
                document.Add(outer);

                document.Close();

                return File(ms.ToArray(), "application/pdf", "RenewalCertificate.pdf");
            }
        }
        private string ConvertAmountToWords(int number)
        {
            if (number == 0) return "zero";

            string[] units = { "", "one", "two", "three", "four", "five", "six",
                       "seven", "eight", "nine", "ten", "eleven",
                       "twelve", "thirteen", "fourteen", "fifteen",
                       "sixteen", "seventeen", "eighteen", "nineteen" };

            string[] tens = { "", "", "twenty", "thirty", "forty", "fifty",
                      "sixty", "seventy", "eighty", "ninety" };

            if (number < 20)
                return units[number];

            if (number < 100)
                return tens[number / 10] + ((number % 10 > 0) ? " " + units[number % 10] : "");

            if (number < 1000)
                return units[number / 100] + " hundred " + ConvertAmountToWords(number % 100);

            if (number < 100000)
                return ConvertAmountToWords(number / 1000) + " thousand " + ConvertAmountToWords(number % 1000);

            return number.ToString();
        }

        [AllowAnonymous]
        [HttpGet("receiptcashbook")]
        public async Task<IActionResult> GetReceipt(string ReceiptNumber)
        {
            try
            {
                // 🔹 Fetch Data
                var data = await (from r in _context.RenewalHistory
                                  join l in _context.GroupLedgerMaster
                                      on r.PaymentFor equals l.LedgerID.ToString()
                                  join f in _context.FeesReceipt
                                      on r.ReceiptNumber equals f.ReceiptNumber
                                  where r.ReceiptNumber == ReceiptNumber
                                  select new
                                  {
                                      r.ReceiptNumber,
                                      r.ReceiptDate,
                                      r.Amount,
                                      f.Remarks,
                                      r.TransactionNo,
                                      r.TransactionDate,
                                      f.AccountNo,
                                      f.FinancialYear,
                                      LedgerName = l.LedgerDescription,
                                      LedgerId = l.LedgerID
                                  }).FirstOrDefaultAsync();

                if (data == null)
                    return NotFound("Receipt not found");

                // 🔹 Convert Amount to Words
                decimal amount = decimal.TryParse(data.Amount, out var amt) ? amt : 0;
                string amountWords = ConvertAmountToWords((int)amount) + " only";

                using (MemoryStream ms = new MemoryStream())
                {
                    var writer = new iText.Kernel.Pdf.PdfWriter(ms);
                    var pdf = new iText.Kernel.Pdf.PdfDocument(writer);
                    var doc = new iText.Layout.Document(pdf);

                    doc.SetMargins(20, 40, 20, 40);

                    var bold = iText.Kernel.Font.PdfFontFactory.CreateFont(iText.IO.Font.Constants.StandardFonts.HELVETICA_BOLD);
                    var normal = iText.Kernel.Font.PdfFontFactory.CreateFont(iText.IO.Font.Constants.StandardFonts.HELVETICA);

                    void AddReceiptCopy()
                    {
                        // 🔹 HEADER
                        doc.Add(new iText.Layout.Element.Paragraph("Goa Medical Council")
                            .SetFont(bold).SetFontSize(11).SetTextAlignment(iText.Layout.Properties.TextAlignment.CENTER)
                            .SetMarginBottom(2));

                        doc.Add(new iText.Layout.Element.Paragraph(
                            "IInd Floor, Faculty Block, G.M.C. Complex,Bambolim, Goa - 403202.Tele : 9975208199")
                            .SetFont(normal).SetFontSize(8).SetTextAlignment(iText.Layout.Properties.TextAlignment.CENTER)
                            .SetMarginBottom(3));

                        doc.Add(new iText.Layout.Element.Paragraph(
                            $"GMC Cash book  Receipt For The Year : {data.FinancialYear}")
                            .SetFont(bold).SetFontSize(10).SetTextAlignment(iText.Layout.Properties.TextAlignment.CENTER)
                            .SetMarginBottom(8));

                        // 🔹 ROW 1: Receipt No | Group Receipt No | Receipt Date
                        var row1Table = new iText.Layout.Element.Table(new float[] { 1, 1, 1 })
                            .UseAllAvailableWidth()
                            .SetBorder(iText.Layout.Borders.Border.NO_BORDER)
                            .SetMarginBottom(3);

                        row1Table.AddCell(new iText.Layout.Element.Cell()
                            .Add(new iText.Layout.Element.Paragraph($"Receipt No : {data.ReceiptNumber}")
                                .SetFont(normal).SetFontSize(10))
                            .SetBorder(iText.Layout.Borders.Border.NO_BORDER)
                            .SetPadding(0).SetMargin(0));

                        row1Table.AddCell(new iText.Layout.Element.Cell()
                            .Add(new iText.Layout.Element.Paragraph(
                                $"Group Receipt No :\n{data.ReceiptNumber}")
                                .SetFont(normal)
                                .SetFontSize(10))
                            .SetBorder(iText.Layout.Borders.Border.NO_BORDER)
                            .SetPadding(0)
                            .SetPaddingLeft(20)
                            .SetMargin(0)
                            .SetTextAlignment(iText.Layout.Properties.TextAlignment.LEFT));

                        row1Table.AddCell(new iText.Layout.Element.Cell()
                            .Add(new iText.Layout.Element.Paragraph(
                                $"Receipt Date:{(data.ReceiptDate.HasValue ? data.ReceiptDate.Value.ToString("dd/MM/yyyy") : "")}")
                                .SetFont(normal).SetFontSize(10))
                            .SetBorder(iText.Layout.Borders.Border.NO_BORDER)
                            .SetPadding(0).SetMargin(0)
                            .SetTextAlignment(iText.Layout.Properties.TextAlignment.RIGHT));

                        doc.Add(row1Table);

                        // 🔹 ROW 2: Amount in Rs | Account No
                        var row2Table = new iText.Layout.Element.Table(new float[] { 1, 1 })
                            .UseAllAvailableWidth()
                            .SetBorder(iText.Layout.Borders.Border.NO_BORDER)
                            .SetMarginBottom(3);

                        row2Table.AddCell(new iText.Layout.Element.Cell()
                            .Add(new iText.Layout.Element.Paragraph($"Amount in Rs: {data.Amount}")
                                .SetFont(normal).SetFontSize(10))
                            .SetBorder(iText.Layout.Borders.Border.NO_BORDER)
                            .SetPadding(0).SetMargin(0));

                        row2Table.AddCell(new iText.Layout.Element.Cell()
                            .Add(new iText.Layout.Element.Paragraph($"Account No: {data.AccountNo ?? ""}")
                                .SetFont(normal).SetFontSize(10))
                            .SetBorder(iText.Layout.Borders.Border.NO_BORDER)
                            .SetPadding(0).SetMargin(0)
                            .SetTextAlignment(iText.Layout.Properties.TextAlignment.RIGHT));

                        doc.Add(row2Table);

                        // 🔹 ROW 3: Amount in Words | Towards
                        var row3Table = new iText.Layout.Element.Table(new float[] { 1, 1 })
                            .UseAllAvailableWidth()
                            .SetBorder(iText.Layout.Borders.Border.NO_BORDER)
                            .SetMarginBottom(3);

                        row3Table.AddCell(new iText.Layout.Element.Cell()
                            .Add(new iText.Layout.Element.Paragraph($"Amount in Words: {amountWords}")
                                .SetFont(normal).SetFontSize(10))
                            .SetBorder(iText.Layout.Borders.Border.NO_BORDER)
                            .SetPadding(0).SetMargin(0));

                        row3Table.AddCell(new iText.Layout.Element.Cell()
                            .Add(new iText.Layout.Element.Paragraph($"Towards: {data.LedgerName}")
                                .SetFont(normal).SetFontSize(10))
                            .SetBorder(iText.Layout.Borders.Border.NO_BORDER)
                            .SetPadding(0).SetMargin(0)
                            .SetTextAlignment(iText.Layout.Properties.TextAlignment.RIGHT));

                        doc.Add(row3Table);

                        // 🔹 ROW 4: Narration (Full Width)
                        doc.Add(new iText.Layout.Element.Paragraph(
                            $"Narration: {data.Remarks ?? ""}")
                            .SetFont(normal).SetFontSize(10)
                            .SetMarginBottom(5));

                        // 🔹 SIGNATURE LINE
                        doc.Add(new iText.Layout.Element.Paragraph(
                            "------------------------------------------------ x ------------------------------------------------ x --------------------------")
                            .SetFont(normal).SetFontSize(9).SetMarginBottom(10));
                    }

                    // 🔹 Add TWO copies of the receipt
                    AddReceiptCopy();
                    AddReceiptCopy();

                    doc.Close();

                    return File(ms.ToArray(), "application/pdf", $"Receipt_{data.ReceiptNumber}.pdf");
                }
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"Error generating receipt: {ex.Message}");
            }
        }

        [AllowAnonymous]
        [HttpGet("types")]
        public async Task<IActionResult> GetTypes()
        {
            var data = await _context.GroupLedgerMaster
                .Where(x => x.Type == "R" || x.Type == "P")
                .Select(x => new
                {
                    Id = x.Type,
                    Name = x.Type == "R" ? "Receipts" : "Payments"
                })
                .Distinct()
                .ToListAsync();

            return Ok(data);
        }

        [AllowAnonymous]
        [HttpGet("ledger-report")]
        public async Task<IActionResult> GetLedgerReport(
  [FromQuery] int? financialYearId,
  [FromQuery] string? ledgerId,
  [FromQuery] string? fromDate,
  [FromQuery] string? toDate)
        {
            try
            {
                // 🔷 Financial Year
                var financialYear = await _context.FinancialYearMaster
                    .AsNoTracking()
                    .Where(f => f.FinYearrId == financialYearId)
                    .Select(f => f.FinancialYear)
                    .FirstOrDefaultAsync();

                // 🔷 Ledger Name
                var ledgerName = await _context.GroupLedgerMaster
                    .AsNoTracking()
                    .Where(l => l.LedgerID == ledgerId)
                    .Select(l => l.LedgerName)
                    .FirstOrDefaultAsync();

                var query = _context.RenewalHistory
                    .AsNoTracking()
                    .AsQueryable();

                // 🔥 Date filter
                DateTime? from = null;
                DateTime? to = null;

                if (!string.IsNullOrEmpty(fromDate) &&
                    DateTime.TryParse(fromDate, out var fd))
                    from = fd.Date;

                if (!string.IsNullOrEmpty(toDate) &&
                    DateTime.TryParse(toDate, out var td))
                    to = td.Date.AddDays(1).AddTicks(-1);

                if (from.HasValue)
                {
                    query = query.Where(r =>
                        r.ReceiptDate >= from.Value ||
                        (r.ReceiptDate == null &&
                         r.TransactionDate >= from.Value));
                }

                if (to.HasValue)
                {
                    query = query.Where(r =>
                        r.ReceiptDate <= to.Value ||
                        (r.ReceiptDate == null &&
                         r.TransactionDate <= to.Value));
                }

                // 🔥 Ledger filter
                if (!string.IsNullOrEmpty(ledgerId))
                {
                    query = query.Where(r => r.PaymentFor == ledgerId);
                }

                var transactions = await query
                    .OrderBy(r => r.ReceiptDate ?? r.TransactionDate)
                    .Select(r => new
                    {
                        Date = r.ReceiptDate ?? r.TransactionDate,
                        GroupReceiptNumber = r.ReceiptNumber,
                        ReceiptNumber = r.ReceiptNumber,
                        Amount = r.Amount
                    })
                    .ToListAsync();

                // 🔷 Total Amount
                var totalAmount = transactions.Sum(x => Convert.ToDecimal(x.Amount));
                // 🔷 Total Count
                var totalCount = transactions.Count;

                return Ok(new
                {
                    Header = new
                    {
                        FinancialYear = financialYear ?? "",
                        LedgerName = ledgerName ?? ""
                    },

                    Data = transactions,

                    Summary = new
                    {
                        TotalCount = totalCount,
                        TotalAmount = totalAmount
                    }
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, ex.Message);
            }
        }

        [AllowAnonymous]
        [HttpGet("Daybook-report")]
        public async Task<IActionResult> GetDaybookReport(
     [FromQuery] int? financialYearId,
     [FromQuery] string? ledgerId,
     [FromQuery] string? fromDate,
     [FromQuery] string? toDate)
        {
            try
            {
                // 🔷 Financial Year
                var financialYear = await _context.FinancialYearMaster
                    .AsNoTracking()
                    .Where(f => f.FinYearrId == financialYearId)
                    .Select(f => f.FinancialYear)
                    .FirstOrDefaultAsync();

                // 🔷 Ledger Name
                var ledgerName = await _context.GroupLedgerMaster
                    .AsNoTracking()
                    .Where(l => l.LedgerID == ledgerId)
                    .Select(l => l.LedgerName)
                    .FirstOrDefaultAsync();

                var query =
                    from renewal in _context.RenewalHistory.AsNoTracking()

                    join receipt in _context.FeesReceipt
                        on renewal.ReceiptNumber equals receipt.ReceiptNumber

                    join ledger in _context.GroupLedgerMaster
                        on renewal.PaymentFor equals ledger.LedgerID

                    select new
                    {
                        ReceiptDate = receipt.ReceiptDate,
                        TransactionDate = renewal.TransactionDate,
                        ReceiptNumber = renewal.ReceiptNumber,
                        Amount = renewal.Amount,
                        PaymentFor = renewal.PaymentFor,
                        Narrations = receipt.Remarks,
                        Type = ledger.Type,
                        Particulars = ledger.LedgerName
                    };

                // 🔥 Date filter
                DateTime? from = null;
                DateTime? to = null;

                if (!string.IsNullOrEmpty(fromDate) &&
                    DateTime.TryParse(fromDate, out var fd))
                {
                    from = fd.Date;
                }

                if (!string.IsNullOrEmpty(toDate) &&
                    DateTime.TryParse(toDate, out var td))
                {
                    to = td.Date.AddDays(1).AddTicks(-1);
                }

                if (from.HasValue)
                {
                    query = query.Where(r =>
                        r.ReceiptDate >= from.Value ||
                        (r.ReceiptDate == null &&
                         r.TransactionDate >= from.Value));
                }

                if (to.HasValue)
                {
                    query = query.Where(r =>
                        r.ReceiptDate <= to.Value ||
                        (r.ReceiptDate == null &&
                         r.TransactionDate <= to.Value));
                }

                // 🔥 Ledger filter
                if (!string.IsNullOrEmpty(ledgerId))
                {
                    query = query.Where(r => r.PaymentFor == ledgerId);
                }

                var transactions = await query
                    .OrderBy(r => r.ReceiptDate ?? r.TransactionDate)
                    .Select(r => new
                    {
                        Date = r.ReceiptDate ?? r.TransactionDate,
                        GroupReceiptNumber = r.ReceiptNumber,
                        ReceiptNumber = r.ReceiptNumber,
                        Amount = r.Amount,
                        PaymentFor = r.PaymentFor,
                        Narrations = r.Narrations,
                        Type = r.Type,
                        Particulars = r.Particulars
                    })
                    .ToListAsync();

                // 🔷 Total Count
                var totalCount = transactions.Count;

                // 🔷 Total Amount
                var totalAmount = transactions.Sum(x =>
                    decimal.TryParse(x.Amount?.ToString(), out var amt)
                        ? amt
                        : 0);

                return Ok(new
                {
                    Header = new
                    {
                        FinancialYear = financialYear ?? "",
                        LedgerName = ledgerName ?? ""
                    },

                    Data = transactions,

                    Summary = new
                    {
                        TotalCount = totalCount,
                        TotalAmount = totalAmount
                    }
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, ex.Message);
            }
        }
    }
}
        