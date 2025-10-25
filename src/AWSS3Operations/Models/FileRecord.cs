using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AWSS3Operations.Models
{
    [Table("FileRecord")]
    public class FileRecord
    {
        [Key]
        public long Id { get; set; }

        [MaxLength(128)]
        public string LibraryCode { get; set; } = default!;

        public int FileStorage { get; set; }

        [MaxLength(1024)]
        public string RelativePath { get; set; } = default!;

        [MaxLength(256)]
        public string? FileName { get; set; }

        [MaxLength(256)]
        public string? ContentType { get; set; }

        public int FileSize { get; set; }
        public DateTime CreatedAt { get; set; }

        public DateTime? ModifiedAt { get; set; }
    }
}
