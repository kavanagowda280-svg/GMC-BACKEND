using GMC.Data;
using GMC.Model;
using GMC.Model.GMC.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion.Internal;
using SkiaSharp;
using System.Net.NetworkInformation;
using ZXing;
using ZXing.Common;

using static System.Runtime.InteropServices.JavaScript.JSType;

namespace GMC.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class PractitionersController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IWebHostEnvironment _environment;
        
        public PractitionersController(AppDbContext context, IWebHostEnvironment environment)
        {
            _context = context;
            _environment = environment;
        }
        // ✅ CREATE PRACTITIONER

        [HttpPost("create")]
        public async Task<IActionResult> CreatePractitioner([FromBody] PractitionerCreate dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            // 🔍 Check Mobile Exists
            var mobileExists = await _context.Practitioners
                .AnyAsync(x => x.MobileNumber == dto.MobileNumber);

          
            if (mobileExists)
                return BadRequest("Mobile number already registered");


            string registrationno;
            DateTime date;

            if(!string.IsNullOrEmpty(dto.RegistrationNo))
            {
                var existregno = await _context.Practitioners
               .AnyAsync(x => x.RegistrationNo == dto.RegistrationNo);
                if (existregno)
                {
                    return BadRequest("Registration number already exist");
                }
                else
                {
                    registrationno = dto.RegistrationNo;
                    date = dto.RegistrationDate ?? DateTime.Now;
                }
                   
            }
            else
            {
                string regno;

                var regForParam = new SqlParameter("@RegistrationFor", dto.RegistrationFor);

                var nextNo = await _context.Database
                    .SqlQueryRaw<int>(@"
        SELECT 
            CASE 
                WHEN ISNULL(MAX(TRY_CAST(RegistrationNo AS INT)),0) < 1000 
                THEN 1000
                ELSE ISNULL(MAX(TRY_CAST(RegistrationNo AS INT)),0) + 1
            END AS Value
        FROM tbl_practitioner
        WHERE RegistrationFor = @RegistrationFor", regForParam)
                    .FirstAsync();

                registrationno = nextNo.ToString();
                date = DateTime.Now;
            }
            // 🔐 Generate password hash ONCE

            string bdte = dto.BirthDate?.ToString("dd-MM-yyyy");
            string hashedPassword = BCrypt.Net.BCrypt.HashPassword(bdte);

            // 🔑 Generate Practitioner UserId
            string practitionerid = await GeneratePractitionerUserIdAsync();

            // 🧾 Begin Transaction
            using var transaction = await _context.Database.BeginTransactionAsync();

            try
            {
                var practitioner2 = new Practitioner
                {
                    PractitionerID = practitionerid,
                    CountryId = "1",
                    StateId = "1",
                    CouncilId = "1",
                    Name = dto.Name,
                    Password = hashedPassword,
                    RegistrationFor = dto.RegistrationFor,
                    RegistrationNo = registrationno,
                    RegistrationDate = date,
                    Title = dto.Title,
                    Gender = dto.Gender,
                    BloodGroup = dto.BloodGroup,
                    ChangeOfName = dto.ChangeOfName,
                    SpouseName = dto.SpouseName,
                    BirthDate = dto.BirthDate,
                    BirthPlace = dto.BirthPlace,
                    Nationality = dto.Nationality,
                    Vote = dto.Vote,
                    EmailID = dto.EmailID,
                    MobileNumber = dto.MobileNumber,
                    CreatedOn = DateTime.Now,
                    CreatedBy = dto.CreatedBy,
                    status="A"
                };

                _context.Practitioners.Add(practitioner2);
                await _context.SaveChangesAsync();

                var user = new User
                {
                    CouncilId = "1",
                    CountryId = "1",
                    StateId = "1",
                    Name = dto.Name,
                    UserName = dto.MobileNumber,
                    MobileNo = dto.MobileNumber,
                    Password = bdte,
                    userId = practitionerid,
                    Role_Id = "2",
                    CreatedOn = DateTime.Now,
                    CreatedBy = dto.CreatedBy
                };

                _context.Users.Add(user);
                await _context.SaveChangesAsync();

                await transaction.CommitAsync();

                return Ok(new
                {
                    message = "Practitioner created successfully",
                    practitionerId = practitioner2.PractitionerID
                 
                });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                return StatusCode(500, ex.Message);
            }
        }



        [HttpPut("update/{pid}")]
        public async Task<IActionResult> UpdatePractitioner(string pid, [FromBody] PractitionerCreate dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            // 🔍 Find existing practitioner
            var practitioner = await _context.Practitioners
                .FirstOrDefaultAsync(x => x.PractitionerID == pid);

            if (practitioner == null)
                return NotFound("Practitioner not found");

            // 🔍 Check Mobile Exists (Exclude current record)
            var mobileExists = await _context.Practitioners
                .AnyAsync(x => x.MobileNumber == dto.MobileNumber
                            && x.PractitionerID != pid);


            using var transaction = await _context.Database.BeginTransactionAsync();

            try
            {
                // 🔄 Update fields
                practitioner.Name = dto.Name;
                if (!string.IsNullOrEmpty(dto.RegistrationFor))
                {
                    practitioner.RegistrationFor = dto.RegistrationFor;
                }
                if (!string.IsNullOrEmpty(dto.RegistrationNo))
                {
                    practitioner.RegistrationNo = dto.RegistrationNo;
                    practitioner.RegistrationDate = dto.RegistrationDate;
                }

                practitioner.Title = dto.Title;
                practitioner.Gender = dto.Gender;
                practitioner.BloodGroup = dto.BloodGroup;
                practitioner.ChangeOfName = dto.ChangeOfName;
                practitioner.SpouseName = dto.SpouseName;
                practitioner.BirthDate = dto.BirthDate;
                practitioner.BirthPlace = dto.BirthPlace;
                practitioner.Nationality = dto.Nationality;
                practitioner.Vote = dto.Vote;
                practitioner.EmailID = dto.EmailID;
                practitioner.MobileNumber = dto.MobileNumber;
                practitioner.status = "A";
                practitioner.UpdatedBy = dto.CreatedBy;
                practitioner.UpdatedOn = DateTime.Now;
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new
                {
                    message = "Practitioner updated successfully",
                    practitionerId = practitioner.PractitionerID
                });
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                return StatusCode(500, ex.Message);
            }
        }


        // 🔑 Generate Unique Practitioner ID
        private async Task<string> GeneratePractitionerUserIdAsync()
        {
            string id;
            var rnd = new Random();

            do
            {
                string timestamp = DateTime.Now.ToString("yyyyMMddHHmmssfff");
                int random = rnd.Next(100, 999);
                id = $"P{timestamp}{random}";

            } while (await _context.Users.AnyAsync(x => x.userId == id));

            return id;
        }

        [AllowAnonymous]
        [HttpGet("list")]
        public async Task<IActionResult> GetPractitionerlist(
       string registartionfor,
       int pageNumber = 1,
       int pageSize = 10)
        {
            if (pageNumber <= 0) pageNumber = 1;
            if (pageSize <= 0) pageSize = 10;

            var query = _context.Practitioners
                .Where(x =>  x.RegistrationFor == registartionfor);

            // Total count for pagination
            var totalRecords = await query.CountAsync();

            var prclist = await query
                .OrderByDescending(x => x.RegistrationNo)
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .Select(x => new
                {
                    PractitionerID = x.PractitionerID,
                    CountryId = "1",
                    StateId = "1",
                    CouncilId = "1",
                    Title = x.Title,
                    Name = (x.Title ?? "") + " " + x.Name,
                    RegistrationFor = x.RegistrationFor,
                    RegistrationNo = x.RegistrationNo,
                    RegistrationDate = x.RegistrationDate,
              
                    Gender = x.Gender,
                    BloodGroup = x.BloodGroup,
                    ChangeOfName = x.ChangeOfName,
                    SpouseName = x.SpouseName,
                    BirthDate = x.BirthDate,
                    BirthPlace = x.BirthPlace,
                    Nationality = x.Nationality,
                    Vote = x.Vote,
                    EmailID = x.EmailID,
                    MobileNumber = x.MobileNumber,
                    CreatedOn = DateTime.Now,
                    CreatedBy = x.CreatedBy,
                    status = x.status
                })
                .ToListAsync();

            var result = new
            {
                TotalRecords = totalRecords,
                PageNumber = pageNumber,
                PageSize = pageSize,
                TotalPages = (int)Math.Ceiling((double)totalRecords / pageSize),
                Data = prclist
            };

            return Ok(result);
        }
        [AllowAnonymous]
        [HttpGet("search")]
        public async Task<IActionResult> SearchPractitioners(string searchText)
        {
            if (string.IsNullOrEmpty(searchText))
            {
                return BadRequest("Search text is required");
            }

            searchText = searchText.Trim();

            var data = await _context.Practitioners
                .Where(x => 
                       ((x.Name ?? "").Contains(searchText) ||
                        (x.RegistrationNo ?? "").Contains(searchText) ||
                        (x.MobileNumber ?? "").Contains(searchText) ||
                        (x.EmailID ?? "").Contains(searchText)))
                .OrderByDescending(x => x.RegistrationNo)
                .Select(x => new
                {
                    PractitionerID = x.PractitionerID,
                    CountryId = "1",
                    StateId = "1",
                    CouncilId = "1",
                    Name = x.Name,
                    RegistrationFor = x.RegistrationFor,
                    RegistrationNo = x.RegistrationNo,
                    RegistrationDate = x.RegistrationDate,
                    Title = x.Title,
                    Gender = x.Gender,
                    BloodGroup = x.BloodGroup,
                    ChangeOfName = x.ChangeOfName,
                    SpouseName = x.SpouseName,
                    BirthDate = x.BirthDate,
                    BirthPlace = x.BirthPlace,
                    Nationality = x.Nationality,
                    Vote = x.Vote,
                    EmailID = x.EmailID,
                    MobileNumber = x.MobileNumber,
                    CreatedOn = DateTime.Now,
                    CreatedBy = x.CreatedBy,
                    status = x.status
                })
                .ToListAsync();

            return Ok(data);
        }


        [AllowAnonymous]
        [HttpGet("practitioner/{id}")]
        public async Task<IActionResult> Practitionerinfo(string id)
        {
            var baseUrl = $"{Request.Scheme}://{Request.Host}/Upload/PractitionerPhotos/1/2/2";
            if (string.IsNullOrEmpty(id))
                return BadRequest("Practitioner ID is required");

            var prc = await (
              from p in _context.Practitioners

                 // Nationality LEFT JOIN
                 join c in _context.NationalityMaster
                     on p.Nationality equals c.NationalityId into cGroup
                 from c in cGroup.DefaultIfEmpty()

                     // Gender LEFT JOIN
                 join g in _context.GenderMaster
                     on p.Gender equals g.GenderId into gGroup
                 from g in gGroup.DefaultIfEmpty()

                     // Eligibility LEFT JOIN
                 join v in _context.PractitionerEligiblity
                     on Convert.ToInt32(p.Vote) equals v.EligibiltyId into vGroup
                 from v in vGroup.DefaultIfEmpty()

                     // Blood Group LEFT JOIN
                 join b in _context.BloodGroupTypeMaster
                     on p.BloodGroup equals b.BloodGroupCode into bGroup
                 from b in bGroup.DefaultIfEmpty()

                     // RegistrationFor LEFT JOIN
                 join r in _context.RegistrationFor
                     on p.RegistrationFor equals r.RegId into rGroup
                 from r in rGroup.DefaultIfEmpty()

                 where p.PractitionerID == id
                 select new
               {
                   PractitionerID = p.PractitionerID,
                   CountryId = "1",
                   StateId = "1",
                   CouncilId = "1",
                   Name = p.Name,
                   RegistrationFor = r.RegForName,
                   RegistrationNo = p.RegistrationNo,
                   RegistrationDate = p.RegistrationDate,
                   Title = p.Title,
                   Gender = g.GenderName,
                   BloodGroup = b.BloodGroupDescription,
                   ChangeOfName = p.ChangeOfName,
                   SpouseName =p.SpouseName,
                   BirthDate = p.BirthDate,
                   BirthPlace = p.BirthPlace,
                   Nationality = c.Nationality,
                   Vote = v.Eligibilty,
                   EmailID = p.EmailID,
                   MobileNumber = p.MobileNumber,
                   CreatedOn = p.CreatedOn,
                   CreatedBy = p.CreatedBy,
                   photo= string.IsNullOrEmpty(p.photo) ? "" : baseUrl+"/"+p.photo,
                   thumb= string.IsNullOrEmpty(p.thumb) ? "" : baseUrl + "/" + p.thumb,
                   sign= string.IsNullOrEmpty(p.practsign) ? "" : baseUrl + "/" + p.practsign,
                   barcode = string.IsNullOrEmpty(p.barcode) ? "" : baseUrl + "/" + p.barcode,
               }
               ).FirstOrDefaultAsync();


            if (prc == null)
                return NotFound("Invalid Practitioner ID");

            return Ok(prc);
        }



        [HttpPost("upload")]
        public async Task<IActionResult> UploadFilepp(IFormFile file, string pid, string type)
        {
            if (file == null || file.Length == 0)
                return BadRequest("No file uploaded.");
            var practitioner = await _context.Practitioners
            .FirstOrDefaultAsync(x => x.PractitionerID == pid);

            if (practitioner == null)
                return NotFound("Practitioner not found.");

            string uploadPath = Path.Combine(_environment.ContentRootPath, "wwwroot/Upload/PractitionerPhotos/1/2/2");

            if (!Directory.Exists(uploadPath))
                Directory.CreateDirectory(uploadPath);

            if (type == "photo")
            {
                string fileName = pid + "_photo" + Path.GetExtension(file.FileName);
                string filePath = Path.Combine(uploadPath, fileName);

                using (var stream = new FileStream(filePath, FileMode.Create))
                {
                    await file.CopyToAsync(stream);
                }



                practitioner.photo = fileName;

                await _context.SaveChangesAsync();

            }
            if (type == "sign")
            {
                string fileName = pid + "_sign" + Path.GetExtension(file.FileName);
                string filePath = Path.Combine(uploadPath, fileName);

                using (var stream = new FileStream(filePath, FileMode.Create))
                {
                    await file.CopyToAsync(stream);
                }



                practitioner.practsign = fileName;

                await _context.SaveChangesAsync();


            }
            if (type == "thumb")
            {
                string fileName = pid + "_thumb" + Path.GetExtension(file.FileName);
                string filePath = Path.Combine(uploadPath, fileName);

                using (var stream = new FileStream(filePath, FileMode.Create))
                {
                    await file.CopyToAsync(stream);
                }



                practitioner.thumb = fileName;

                await _context.SaveChangesAsync();


            }
            return Ok(new
            {
                message = type + " uploaded successfully",
                result = "success"
            });
        }

        // ✅ Generate Barcode (only pid parameter)
        [AllowAnonymous]
        [HttpGet("generatebarcode")]
        public async Task<IActionResult> GenerateBarcode(string pid)
        {
            if (string.IsNullOrWhiteSpace(pid))
                return BadRequest("PID is required");

            // ✅ Generate Full URL for QR
            string qrContent = $"https://localhost:44377/PractitionerView?pid={pid}";

            // ✅ Get Practitioner
            var practitioner = await _context.Practitioners
                .FirstOrDefaultAsync(x => x.PractitionerID == pid);

            if (practitioner == null)
                return NotFound("Practitioner not found");

            // ✅ Create QR Code
            var writer = new ZXing.SkiaSharp.BarcodeWriter
            {
                Format = ZXing.BarcodeFormat.QR_CODE,
                Options = new ZXing.Common.EncodingOptions
                {
                    Width = 500,
                    Height = 500,
                    Margin = 2
                }
            };

            using var bitmap = writer.Write(qrContent);

            // ✅ Dynamic Folder Path (better than hardcoding 1/2/2)
            string uploadPath = Path.Combine(_environment.ContentRootPath, "wwwroot/Upload/PractitionerPhotos/1/2/2");
            if (!Directory.Exists(uploadPath))
                Directory.CreateDirectory(uploadPath);

            string fileName = $"{pid}_barcode.png";
            string filePath = Path.Combine(uploadPath, fileName);

            // ✅ Save QR Image
            using (var image = SkiaSharp.SKImage.FromBitmap(bitmap))
            using (var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100))
            using (var stream = System.IO.File.Open(filePath, FileMode.Create))
            {
                data.SaveTo(stream);
            }

            // ✅ Update Database
            practitioner.barcode = fileName;
            _context.Practitioners.Update(practitioner);
            await _context.SaveChangesAsync();

            return Ok(new
            {
                Message = "QR Code generated successfully",
                ScanUrl = qrContent,
                FileName = fileName
            });
        }

        // ✅ Clean URL endpoint
        [AllowAnonymous]
        [HttpGet("/practitionerdetailes")]
        public IActionResult GetBarcode(string pid)
        {
            if (string.IsNullOrEmpty(pid))
                return BadRequest("PID is required");

            string filePath = Path.Combine(
                _environment.WebRootPath,
                "Upload",
                "Barcodes",
                pid + ".png"
            );

            if (!System.IO.File.Exists(filePath))
                return NotFound("Barcode not found");

            var bytes = System.IO.File.ReadAllBytes(filePath);

            return File(bytes, "image/png");
        }


        [AllowAnonymous]
        [HttpPost("makeperment")]
        public async Task<IActionResult> MakePerment(string practitionerId)
        {
            if (string.IsNullOrEmpty(practitionerId))
                return BadRequest("PractitionerId is required");

            var practitioner = await _context.Practitioners
                .FirstOrDefaultAsync(x => x.PractitionerID == practitionerId);
            string regno;
            string prcarchive = practitioner.RegistrationNo;

            var regForParam = new SqlParameter("@RegistrationFor", "1");

            var nextNo = await _context.Database
                .SqlQueryRaw<int>(@"
        SELECT 
            CASE 
                WHEN ISNULL(MAX(TRY_CAST(RegistrationNo AS INT)),0) < 1000 
                THEN 1000
                ELSE ISNULL(MAX(TRY_CAST(RegistrationNo AS INT)),0) + 1
            END AS Value
        FROM tbl_practitioner
        WHERE RegistrationFor = @RegistrationFor", regForParam)
                .FirstAsync();

           string registrationno = nextNo.ToString();
          
            if (practitioner == null)
                return NotFound("Practitioner not found");


            // ✅ Update RegistrationFor = 1 (Permanent)
            practitioner.RegistrationFor = "1";
            practitioner.RegistrationNo = registrationno;
            practitioner.PrcNoArchive = prcarchive;
            // ✅ Optional: update date
            practitioner.RegistrationDate = DateTime.Now;
            practitioner.UpdatedBy = "Admin";
            practitioner.UpdatedOn = DateTime.Now;
            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Registration updated to permanent successfully",
                practitionerId = practitionerId
            });
        }



        [AllowAnonymous]
        [HttpPost("uploaddocument")]
        public async Task<IActionResult> UploadDocument(
     [FromQuery] string pid,
     [FromQuery] string documentType,
     [FromQuery] string documentName,
     [FromQuery] string? applicationId,
     IFormFile file)
        {
            try
            {
                // 🔹 Validate
                if (string.IsNullOrWhiteSpace(pid) ||
                    string.IsNullOrWhiteSpace(documentType) ||
                    string.IsNullOrWhiteSpace(documentName) ||
                    file == null || file.Length == 0)
                {
                    return BadRequest("Invalid input");
                }

                // 🔹 Validate practitioner
                var practitioner = await _context.Practitioners
                    .FirstOrDefaultAsync(x => x.PractitionerID == pid);

                if (practitioner == null)
                    return NotFound("Practitioner not found");

                // 🔹 If applicationId provided → validate application
                Application? app = null;

                if (!string.IsNullOrWhiteSpace(applicationId))
                {
                    app = await _context.Application
                        .FirstOrDefaultAsync(x =>
                            x.ApplicationId == applicationId &&
                            x.PractitionerId == pid);

                    if (app == null)
                        return NotFound("Application not found");
                }

                // 📁 Folder path
                string uploadPath;

                if (!string.IsNullOrWhiteSpace(applicationId))
                {
                    uploadPath = Path.Combine(
                        _environment.ContentRootPath,
                        $"wwwroot/Upload/Practitionerdocuments/{pid}/{applicationId}");
                }
                else
                {
                    uploadPath = Path.Combine(
                        _environment.ContentRootPath,
                        $"wwwroot/Upload/Practitionerdocuments/{pid}");
                }

                if (!Directory.Exists(uploadPath))
                    Directory.CreateDirectory(uploadPath);

                // 📄 File name
                string safeName = Path.GetFileNameWithoutExtension(file.FileName)
                    .Replace("_", "-");

                string ext = Path.GetExtension(file.FileName);

                string fileName = $"{pid}_{DateTime.Now.Ticks}_{safeName}{ext}";

                string fullPath = Path.Combine(uploadPath, fileName);

                // 💾 Save file
                using (var stream = new FileStream(fullPath, FileMode.Create))
                {
                    await file.CopyToAsync(stream);
                }

                // 🔥 Generate DocumentId
                var documentId = await GenerateDocumentIdAsync();

                // 🔹 Existing document check
                var existingDoc = await _context.PractitionerDocumentDetails
                    .FirstOrDefaultAsync(x =>
                        x.PractitionerID == pid &&
                        x.DocumentType == documentType &&
                        (
                            (!string.IsNullOrWhiteSpace(applicationId)
                                ? x.ApplicationId == applicationId
                                : string.IsNullOrWhiteSpace(x.ApplicationId))
                        ));

                // 📄 Relative path
                string relativePath =
                    !string.IsNullOrWhiteSpace(applicationId)
                    ? $"/Upload/Practitionerdocuments/{pid}/{applicationId}/{fileName}"
                    : $"/Upload/Practitionerdocuments/{pid}/{fileName}";

                if (existingDoc != null)
                {
                    // ✅ Update
                    existingDoc.DocumentName = documentName;
                    existingDoc.DocumentPath = relativePath;
                    existingDoc.DocumentSize = file.Length.ToString();
                    existingDoc.FileExtn = ext;
                    existingDoc.CreatedOn = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                }
                else
                {
                    // ✅ Insert
                    var doc = new PractitionerDocumentDetails
                    {
                        DocumentId = documentId,
                        PractitionerID = pid,
                        ApplicationId = applicationId,
                        DocumentName = documentName,
                        DocumentType = documentType,
                        DocumentPath = relativePath,
                        DocumentSize = file.Length.ToString(),
                        FileExtn = ext,
                        CreatedBy = pid,
                        CreatedOn = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                        PhotoYN = "N",
                        BCodeYN = "N",
                        Sync_Yn = "N",
                        ApprovedBy = "",
                        ApprovedDate = ""
                    };

                    _context.PractitionerDocumentDetails.Add(doc);
                }

                // 🔹 Update application status only if application exists
                if (app != null)
                {
                    app.DocumentStatus = "P";
                }

                await _context.SaveChangesAsync();

                return Ok(new
                {
                    message = "Document uploaded successfully",
                    applicationId = applicationId,
                    
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = ex.Message,
                    inner = ex.InnerException?.Message
                });
            }
        }
        [AllowAnonymous]
        [HttpGet("getdocuments")]
        public async Task<IActionResult> GetDocuments(
        [FromQuery] string pid,
        [FromQuery] string? applicationId)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(pid))
                {
                    return BadRequest(new
                    {
                        result = "error",
                        message = "PractitionerId is required"
                    });
                }

                var baseUrl = $"{Request.Scheme}://{Request.Host}";

                // 🔹 Query
                var query = _context.PractitionerDocumentDetails
                    .Where(x => x.PractitionerID == pid);

                // 🔹 If ApplicationId passed → filter by application
                if (!string.IsNullOrWhiteSpace(applicationId))
                {
                    query = query.Where(x => x.ApplicationId == applicationId);
                }

                var data = await query
                    .OrderByDescending(x => x.CreatedOn)
                    .ToListAsync();

                // 🔹 Group Data
                var groupedData = data
                    .GroupBy(x => x.DocumentName)
                    .Select(g => new
                    {
                        DocumentName = g.Key,

                        Documents = g.Select(x => new
                        {
                            x.DocumentId,
                            x.PractitionerID,
                            x.ApplicationId,
                            x.DocumentType,
                            x.DocumentSize,
                            x.FileExtn,
                            x.CreatedOn,
                            x.ApprovedBy,
                            x.ApprovedDate,

                            DocumentUrl =
                                !string.IsNullOrEmpty(x.DocumentPath) &&
                                x.DocumentPath.StartsWith("http",
                                    StringComparison.OrdinalIgnoreCase)
                                ? x.DocumentPath
                                : baseUrl + (x.DocumentPath ?? "")
                        }).ToList()
                    }).ToList();

                return Ok(new
                {
                    result = "success",
                    applicationId = applicationId,
                    count = groupedData.Count,
                    data = groupedData
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    result = "error",
                    message = ex.Message
                });
            }
        }
        private async Task<string> GenerateDocumentIdAsync()
        {
            string id;
            var rnd = new Random();

            do
            {
                string timestamp = DateTime.Now.ToString("yyyyMMddHHmmssfff");
                int random = rnd.Next(100, 999);
                id = $"D{timestamp}{random}";
            }
            while (await _context.PractitionerDocumentDetails
                .AnyAsync(x => x.DocumentId == id));

            return id;
        }

        private string GenerateApplicationId()
        {
            string datePart = DateTime.Now.ToString("yyyyMMddHHmmssfff");

            // 3-char unique from GUID
            string uniquePart = Guid.NewGuid().ToString("N").Substring(0, 3).ToUpper();

            return $"APP{datePart}{uniquePart}";
        }

        /// <summary>
        /// Apply for a service/ledger
        /// LED1: No documents needed → Payment only
        /// Other Ledgers: Full workflow (Documents → Verification → Payment)
        /// </summary>
        [AllowAnonymous]
        [HttpPost("apply")]
        public async Task<IActionResult> ApplyService(string practitionerId, string ledgerId)
        {
            // Add this after practitioner check
            var ledger = await _context.GroupLedgerMaster
                .FirstOrDefaultAsync(x => x.LedgerID == ledgerId);

            if (ledger == null)
                return BadRequest("Ledger not found");

            // 🔹 Validate Practitioner
            var practitioner = await _context.Practitioners
                .FirstOrDefaultAsync(x => x.PractitionerID == practitionerId);

            if (practitioner == null)
                return BadRequest("Practitioner not found");


            // 🔹 Check existing application
            var existingApp = await _context.Application
                .Where(x => x.PractitionerId == practitionerId && x.LedgerId == ledgerId)
                .OrderByDescending(x => x.CreatedDate)
                .FirstOrDefaultAsync();

            if (existingApp != null)
            {
                // ✅ CASE 1: Completed → Create FRESH new application
                if (existingApp.ApplicationStatus == "C")
                {
                    var newApp = new Application
                    {
                        ApplicationId = GenerateApplicationId(),
                        PractitionerId = practitionerId,
                        LedgerId = ledgerId,
                        CouncilId = "1",
                        StateId = "1",
                        CountryId = "1",
                        ApplicationStatus = "P",
                        DocumentStatus = GetInitialDocumentStatus(ledgerId),  // ✅ LED1 = "A", others = "N"
                        PaymentStatus = "N",
                        CreatedDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                    };

                    _context.Application.Add(newApp);
                    await _context.SaveChangesAsync();

                    var (stepNumber, nextStep) = GetNextStep(newApp, ledgerId);  // ✅ Pass ledgerId

                    return Ok(new
                    {
                        isResume = false,
                        isNewAfterCompletion = true,
                        message = "New application started",
                        applicationId = newApp.ApplicationId,
                        previousApplicationId = existingApp.ApplicationId,
                        step = stepNumber,
                        nextStep = nextStep
                    });
                }

                // ✅ CASE 2: In Progress → Resume at correct step
                var (stepNum, step) = GetNextStep(existingApp, ledgerId);  // ✅ Pass ledgerId

                return Ok(new
                {
                    isResume = stepNum > 1,
                    message = stepNum == 1 ? "Start Application" : "View Progress",
                    applicationId = existingApp.ApplicationId,
                    step = stepNum,
                    nextStep = step,
                    documentStatus = existingApp.DocumentStatus,
                    paymentStatus = existingApp.PaymentStatus,
                    applicationStatus = existingApp.ApplicationStatus
                });
            }

            // ✅ CASE 3: No existing app → Create new
            var app = new Application
            {
                ApplicationId = GenerateApplicationId(),
                PractitionerId = practitionerId,
                LedgerId = ledgerId,
                CouncilId = "1",
                StateId = "1",
                CountryId = "1",
                ApplicationStatus = "P",
                DocumentStatus = GetInitialDocumentStatus(ledgerId),  // ✅ LED1 = "A", others = "N"
                PaymentStatus = "N",
                CreatedDate = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
            };

            _context.Application.Add(app);
            await _context.SaveChangesAsync();

            var (initialStep, initialNextStep) = GetNextStep(app, ledgerId);  // ✅ Pass ledgerId

            return Ok(new
            {
                isResume = false,
                message = "Application Created",
                applicationId = app.ApplicationId,
                step = initialStep,
                nextStep = initialNextStep
            });
        }

        /// <summary>
        /// Get initial document status based on ledger type
        /// LED1: Documents not required (set to "A" - approved automatically)
        /// Other: Documents required (set to "N" - not started)
        /// </summary>
        private string GetInitialDocumentStatus(string ledgerId)
        {
            return ledgerId == "LED1" ? "A" : "N";
        }

        /// <summary>
        /// Get next step based on ledger type
        /// LED1 WORKFLOW: (No docs/verification needed)
        ///   Step 1: Application Created
        ///   Step 2: Payment
        ///   Step 3: Completed
        ///
        /// OTHER LEDGERS WORKFLOW: (Full workflow)
        ///   Step 1: Fresh application
        ///   Step 2: Upload documents
        ///   Step 3: Documents pending verification
        ///   Step 4: Documents approved → Payment
        ///   Step 5: Payment processing
        ///   Step 6: Payment approved → Certificate
        ///   Step 7: Completed
        /// </summary>
        private (int step, string nextStep) GetNextStep(Application app, string ledgerId)
        {
            // ═══════════════════════════════════════════════════════════════════════════
            // LED1 WORKFLOW (No documents/verification required)
            // ═══════════════════════════════════════════════════════════════════════════
            if (ledgerId == "LED1")
            {
                // Step 1: Fresh application (documents auto-approved)
                if (app.PaymentStatus == "N" && app.ApplicationStatus == "P")
                    return (1, "Payment");

                // Step 2: Payment submitted → waiting for payment approval
                if (app.PaymentStatus == "P")
                    return (2, "PaymentProcessing");

                // Step 3: Payment approved → completed
                if (app.PaymentStatus == "A" && app.ApplicationStatus == "A")
                    return (3, "Completed");

                return (1, "Payment"); // fallback for LED1
            }

            // ═══════════════════════════════════════════════════════════════════════════
            // OTHER LEDGERS WORKFLOW (Full workflow with documents)
            // ═══════════════════════════════════════════════════════════════════════════

            // Step 1: Fresh application — nothing done yet
            if (app.DocumentStatus == "N" &&
                app.PaymentStatus == "N" &&
                app.ApplicationStatus == "P")
                return (1, "UploadDocuments");

            // Step 2: Documents still being uploaded
            if (app.DocumentStatus == "N" && app.PaymentStatus == "N")
                return (2, "UploadDocuments");

            // Step 3: Documents submitted → waiting for admin verification
            if (app.DocumentStatus == "P")
                return (3, "Verification");

            // Step 4: Documents approved → proceed to payment
            if (app.DocumentStatus == "A" && app.PaymentStatus == "N")
                return (4, "Payment");

            // Step 5: Payment submitted → waiting for payment approval
            if (app.PaymentStatus == "P")
                return (5, "PaymentProcessing");

            // Step 6: Payment approved → issue certificate
            if (app.PaymentStatus == "A" && app.ApplicationStatus == "P")
                return (6, "Certificate");

            // Step 7: Fully completed
            if (app.ApplicationStatus == "C")
                return (7, "Completed");

            return (1, "Start"); // fallback
        }
     
        [AllowAnonymous]
        [HttpPost("approve-document")]
        public async Task<IActionResult> ApproveDocument(
    string applicationId, string documentId, string approvedBy)
        {
            // 🔹 Fetch the application first (fail fast)
            var app = await _context.Application
                .FirstOrDefaultAsync(x => x.ApplicationId == applicationId);

            if (app == null)
                return NotFound("Application not found");

            // 🔹 Fetch the specific document
            var doc = await _context.PractitionerDocumentDetails
                .FirstOrDefaultAsync(x => x.ApplicationId == applicationId &&
                                      x.DocumentId == documentId);

            if (doc == null)
                return BadRequest("Document not found");

            // 🔹 Prevent re-approving an already approved document
            if (!string.IsNullOrWhiteSpace(doc.ApprovedBy))
                return BadRequest(new
                {
                    message = "Document already approved",
                    documentId = documentId,
                    approvedBy = doc.ApprovedBy,
                    approvedDate = doc.ApprovedDate
                });

            // 🔹 Mark this document as approved
            doc.ApprovedBy = approvedBy;
            doc.ApprovedDate = DateTime.Now.ToString("dd MMM yyyy hh:mm tt").ToUpper();

            await _context.SaveChangesAsync();

            // 🔹 Count total vs approved docs for this application
            var allDocs = await _context.PractitionerDocumentDetails
                .Where(x => x.ApplicationId == applicationId)
                .ToListAsync();

            int totalDocs = allDocs.Count;
            int approvedDocs = allDocs.Count(x => x.ApprovedBy != null);
            bool allDocsApproved = totalDocs == approvedDocs;

            // 🔹 If ALL documents approved → update Application status
            if (allDocsApproved)
            {
                app.DocumentStatus = "A"; // All Approved
                app.ApplicationStatus = "P"; // In Progress (moves to Payment step)
                await _context.SaveChangesAsync();

                return Ok(new
                {
                    message = "All documents approved successfully!",
                    documentId = documentId,
                    approvedBy = doc.ApprovedBy,
                    approvedDate = doc.ApprovedDate,
                    allDocumentsApproved = true,
                    approvedCount = approvedDocs,
                    totalCount = totalDocs,
                    applicationStatus = app.ApplicationStatus,
                    documentStatus = app.DocumentStatus,
                    nextStep = "Payment",
                    step = 4
                });
            }

            // 🔹 Still pending documents remaining
            return Ok(new
            {
                message = "Document approved successfully",
                documentId = documentId,
                approvedBy = doc.ApprovedBy,
                approvedDate = doc.ApprovedDate,
                allDocumentsApproved = false,
                approvedCount = approvedDocs,
                totalCount = totalDocs,
                pendingCount = totalDocs - approvedDocs,
                 nextStep = "Approve Remaining Documents",
                step = 3
            });
        }

        // Called on page load, login, refresh — NEVER creates anything
        [AllowAnonymous]
        [HttpGet("check-status")]
        public async Task<IActionResult> CheckStatus(string practitionerId, string ledgerId)
        {
            var allApps = await _context.Application
                .Where(x => x.PractitionerId == practitionerId && x.LedgerId == ledgerId)
                .ToListAsync();

            if (!allApps.Any())
                return Ok(new
                {
                    showButton = "Apply",
                    applicationExists = false,
                    message = "No application found"
                });

            // ✅ Always prefer active (non-completed) application first
            var activeApp = allApps.FirstOrDefault(x => x.ApplicationStatus != "C");

            // ✅ If no active app, get the latest completed one
            var existingApp = activeApp ?? allApps
                .OrderByDescending(x => DateTime.Parse(x.CreatedDate)) // ✅ Parse as DateTime
                .First();

            // Completed → Show Apply button for new application
            if (existingApp.ApplicationStatus == "C")
                return Ok(new
                {
                    showButton = "Apply",
                    applicationExists = true,
                    isCompleted = true,
                    previousApplicationId = existingApp.ApplicationId,
                    message = "Previous application completed. You can apply again."
                });

            // In progress → Show View Progress button
            var result = GetNextStep(existingApp, ledgerId);
            int stepNumber = result.step;
            string nextStep = result.nextStep;

            return Ok(new
            {
                showButton = "ViewProgress",       // ✅ Always correct now
                applicationExists = true,
                applicationId = existingApp.ApplicationId,
                step = stepNumber,
                nextStep = nextStep,
                documentStatus = existingApp.DocumentStatus,
                paymentStatus = existingApp.PaymentStatus,
                applicationStatus = existingApp.ApplicationStatus,
                message = "Application in progress"
            });
        }
        [AllowAnonymous]

        [HttpGet("application-details")]
        public async Task<IActionResult> GetApplicationDetails(string? ledgerId)
        {
            var data = await (
                from app in _context.Application
                join prac in _context.Practitioners
                    on app.PractitionerId equals prac.PractitionerID
                join ledger in _context.GroupLedgerMaster
                    on app.LedgerId equals ledger.LedgerID
                // ✅ Exclude Completed applications + Optional ledger filter
                where (app.ApplicationStatus ?? "").Trim().ToUpper() != "C" &&
                      
   
                      (string.IsNullOrEmpty(ledgerId) || app.LedgerId == ledgerId)
                select new
                {
                    RegistrationNo = prac.RegistrationNo,
                    RegistrationDate = prac.RegistrationDate,
                    Name = (prac.Title ?? "") + " " + prac.Name,
                    PractitionerId = prac.PractitionerID,
                    ApplicationId = app.ApplicationId,
                    AppliedDate = app.CreatedDate,
                    PaymentStatus =
                        app.PaymentStatus == "N" ? "Not Done" :
                        app.PaymentStatus == "P" ? "Pending" :
                        app.PaymentStatus == "A" ? "Approved" :
                        app.PaymentStatus == "R" ? "Rejected" :
                        "Unknown",
                    DocumentStatus =
                        app.DocumentStatus == "N" ? "Not Uploaded" :
                        app.DocumentStatus == "P" ? "Pending" :
                        app.DocumentStatus == "A" ? "Approved" :
                        app.DocumentStatus == "R" ? "Rejected" :
                        "Unknown"
                }
            ).ToListAsync();

            return Ok(data);
        }
        [AllowAnonymous]
       
        [HttpPost("complete-application")]
        public async Task<IActionResult> CompleteApplication([FromBody] Application model)
        {
            var app = await _context.Application
                .FirstOrDefaultAsync(x => x.ApplicationId == model.ApplicationId);
            var p = await _context.Practitioners
    .FirstOrDefaultAsync(p => p.PractitionerID == app.PractitionerId);

            if (app == null)
                return NotFound("Application not found");

            if (app.LedgerId == "LED13")
            {
                if (p == null)
                    return NotFound("Practitioner not found");

                if (string.IsNullOrWhiteSpace(p.ChangeOfName))
                {
                    return BadRequest(new
                    {
                        success = false,

                        message = "Please enter the new name before approval (Change of Name service)."
                        
                    });
                }
            }

            var documentStatus = app.DocumentStatus?.Trim().ToUpper() ?? "";
            var paymentStatus = app.PaymentStatus?.Trim().ToUpper() ?? "";

            // ✅ Already approved
            if (app.ApplicationStatus == "C")
                return BadRequest("Application already approved successfully");

           
            

            // ✅ BOTH must be approved
            if (documentStatus == "A" && paymentStatus == "A")
            {
                app.ApplicationStatus = "C";
                await _context.SaveChangesAsync();

                return Ok(new
                {
                    success = true,
                    applicationStatus = "C",
                    message = "Application Approved Successfully",
                    documentStatus = documentStatus,
                    paymentStatus = paymentStatus
                });
            }

            if (documentStatus != "A" && paymentStatus != "A")
            {
                return BadRequest(new
                {
                    success = false,
                    applicationStatus = app.ApplicationStatus,
                    message = "Please Verify Both Document and Payment",
                    documentStatus = documentStatus,
                    paymentStatus = paymentStatus
                });
            }

            if (documentStatus == "A" && paymentStatus != "A")
            {
                return BadRequest(new
                {
                    success = false,
                    applicationStatus = app.ApplicationStatus,
                    message = "Complete Payment Verification",
                    documentStatus = documentStatus,
                    paymentStatus = paymentStatus
                });
            }

            if (paymentStatus == "A" && documentStatus != "A")
            {
                return BadRequest(new
                {
                    success = false,
                    applicationStatus = app.ApplicationStatus,
                    message = "Complete Document Verification",
                    documentStatus = documentStatus,
                    paymentStatus = paymentStatus
                });
            }

            return BadRequest("Invalid status");
        }

        [AllowAnonymous]
        [HttpPost("save-reason-address")]
        public async Task<IActionResult> SaveReasonAddress(
    string applicationId,
    string practitionerId,
    string ledgerId,
    string reason,
    string address)
        {
            // 🔹 Validate Application
            var app = await _context.Application
                .FirstOrDefaultAsync(x => x.ApplicationId == applicationId
                                      && x.PractitionerId == practitionerId);

            if (app == null)
                return NotFound("Application not found");

            // 🔥 CHECK IF ALREADY EXISTS
            var existing = await _context.GOSApplicationDetails
                .FirstOrDefaultAsync(x =>
                    x.ApplicationId == applicationId &&
                    x.PractitionerId == practitionerId &&
                    x.LedgerId == ledgerId);

            if (existing != null)
            {
                // ✅ UPDATE (same application)
                existing.Reason = reason;
                existing.Address = address;
                existing.UpdatedBy = practitionerId;

                _context.GOSApplicationDetails.Update(existing);
            }
            else
            {
                // ✅ INSERT (first time only)
                var remark = new GOSApplicationDetails
                {
                    CountryId = "1",
                    StateId = "1",
                    CouncilId = "1",
                    ApplicationId = applicationId,
                    PractitionerId = practitionerId,
                    LedgerId = ledgerId,
                    Reason = reason,
                    Address = address,
                    CreatedBy = practitionerId,
                    CreatedDate = DateTime.Now
                };

                _context.GOSApplicationDetails.Add(remark);
            }

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Saved successfully",
                applicationId
            });
        }

        [AllowAnonymous]
        [HttpGet("get-gos-details/{ledgerId}")]
        public async Task<IActionResult> GetGOSDetails(string ledgerId, string ApplicationId, string PractitionerId)
        {
            if (string.IsNullOrEmpty(ledgerId))
                return BadRequest("LedgerId is required");

            var data = await _context.GOSApplicationDetails
                .Where(x => x.ApplicationId == ApplicationId
                )
                .Select(x => new
                {
                    x.PractitionerId,
                    x.LedgerId,
                    x.ApplicationId,
                    x.Address,
                    x.Reason
                })
                .FirstOrDefaultAsync();

            if (data == null)
                return NotFound("No data found");

            return Ok(data);
        }
       
    }

}

