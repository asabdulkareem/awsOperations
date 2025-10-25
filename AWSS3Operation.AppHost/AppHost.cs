var builder = DistributedApplication.CreateBuilder(args);

//builder.AddProject<Projects.S3Migrator>("s3migrator");

builder.AddProject<Projects.FileUpload>("fileupload");

builder.AddProject<Projects.AWSS3Operations>("awss3operations");

builder.Build().Run();
