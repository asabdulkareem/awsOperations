namespace AWSS3Operations.Models
{
    public class AwsOptions
    {
        public string Region { get; set; } = "us-east-1";
        public string BucketName { get; set; } = "";
        public string Prefix { get; set; } = "";
        //public string StorageClass { get; set; } = "STANDARD";
        //public string ServerSideEncryption { get; set; } = "AES256";
        public bool ForcePathStyle { get; set; } = false;
        public string AWS_Key_Id { get; set; } = "";
        public string AWS_Secret_Key { get; set; } = "";
    }
}
