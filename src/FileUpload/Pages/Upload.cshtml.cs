using FileUpload.Data;
using FileUpload.Model;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FileUpload.Pages
{
    public class UploadModel : PageModel
    {
        private readonly AppDbContext _context;
        private readonly IWebHostEnvironment _environment;
        private readonly IConfiguration _configuration;
        public UploadModel(AppDbContext context, IWebHostEnvironment environment, IConfiguration configuration)
        {
            _context = context;
            _environment = environment;
            _configuration = configuration;
        }

        [BindProperty]
        public string LibraryCode { get; set; } = default!;

        [BindProperty]
        public IFormFile FileUpload { get; set; } = default!;

        public string Message { get; set; } = string.Empty;

        public void OnGet() { }

        public async Task<IActionResult> OnPostAsync()
        {
            if (FileUpload == null || FileUpload.Length == 0)
            {
                ModelState.AddModelError("", "Please select a file.");
                return Page();
            }
            var fileShareLocation = _configuration["FileShareLocation"];
            if (string.IsNullOrWhiteSpace(fileShareLocation))
            {
                ModelState.AddModelError("", "File share location is not configured.");
                return Page();
            }
            string uploadsFolder = Path.Combine(fileShareLocation, LibraryCode);
            Directory.CreateDirectory(uploadsFolder);

            string filePath = Path.Combine(uploadsFolder, FileUpload.FileName);
            using (var stream = new FileStream(filePath, FileMode.Create))
            {
                await FileUpload.CopyToAsync(stream);
            }

            var record = new FileRecord
            {
                LibraryCode = LibraryCode,
                FileName = FileUpload.FileName,
                ContentType = FileUpload.ContentType,
                RelativePath = Path.Combine(LibraryCode, FileUpload.FileName),
                FileStorage = 0, // 0 = Local, 1 = S3, etc.
                CreatedAt = DateTime.UtcNow
            };

            _context.FileRecords.Add(record);
            await _context.SaveChangesAsync();

            Message = "File uploaded successfully!";
            return Page();
        }
    }
}
