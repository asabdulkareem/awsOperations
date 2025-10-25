namespace AWSS3Operations.DTOs
{
    public class FileItemDto
    {
        public string Key { get; set; } = string.Empty;
        public long Size { get; set; }
        public DateTimeOffset LastModified { get; set; }
    }
}
