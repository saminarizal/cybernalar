# Terraform yang sengaja tidak aman (target fixture Checkov, KICS, Trivy). Tidak pernah di-apply;
# tidak ada provider credential di repo ini.
resource "aws_s3_bucket" "dokumen_mahasiswa" {
  bucket = "vulnlab-dokumen-mahasiswa"
}

resource "aws_s3_bucket_acl" "dokumen_mahasiswa" {
  bucket = aws_s3_bucket.dokumen_mahasiswa.id
  acl    = "public-read"
}

resource "aws_security_group" "portal" {
  name = "vulnlab-portal"
  ingress {
    description = "SSH dari mana saja"
    from_port   = 22
    to_port     = 22
    protocol    = "tcp"
    cidr_blocks = ["0.0.0.0/0"]
  }
}

resource "aws_db_instance" "portal" {
  identifier          = "vulnlab-portal"
  engine              = "postgres"
  instance_class      = "db.t3.micro"
  allocated_storage   = 20
  username            = "portal"
  password            = "portal-sandi-uji-123"
  publicly_accessible = true
  storage_encrypted   = false
  skip_final_snapshot = true
}
