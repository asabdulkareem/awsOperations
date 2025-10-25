namespace S3Migrator.Services
{
    public class MigrationOptions
    {
        public string SourceRoot { get; set; } = "";
        public int BatchSize { get; set; } = 2000;
        public int MaxDegreeOfParallelism { get; set; } = 64;
        public int DbUpdateBatchSize { get; set; } = 200;
        public string? LibraryCode { get; set; }
        public string S3KeyFormat { get; set; } = "{library}/{relativePath}";
        public bool HeadCheckIfAlreadyMoved { get; set; } = false;
        public bool SkipIfS3Exists { get; set; } = true;
    }
    public class S3Options
    {
        public string Region { get; set; } = "us-east-1";
        public string Bucket { get; set; } = "";
        public string Prefix { get; set; } = "";
        public string StorageClass { get; set; } = "STANDARD";
        public string ServerSideEncryption { get; set; } = "AES256";
        public bool ForcePathStyle { get; set; } = false;
        public string AWS_Key_Id { get; set; } = "";
        public string AWS_Secret_Key { get; set; } = "";
    }
}
