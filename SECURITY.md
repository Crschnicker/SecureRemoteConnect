# Security Policy

## Supported Versions

| Version | Supported |
|---------|-----------|
| 1.x     | Yes       |

## Reporting a Vulnerability

If you discover a security vulnerability, please report it responsibly:

1. **Do not** open a public GitHub issue
2. Email the maintainers directly or use GitHub's private vulnerability reporting feature
3. Include a description of the vulnerability, steps to reproduce, and potential impact

We will acknowledge receipt within 48 hours and aim to release a fix within 7 days for critical issues.

## Security Design

SecureRemoteConnect is designed for CMMC (Cybersecurity Maturity Model Certification) environments:

- All cryptography uses FIPS 140-2 validated modules (Windows CNG/SChannel)
- TLS 1.2+ with AES-GCM cipher suites only
- Password hashing via PBKDF2-HMACSHA256 with 600,000 iterations
- Session tokens generated from CSPRNG (256-bit)
- Rate limiting and IP-based lockout on authentication
- Maximum 1 concurrent session by default
- Full audit logging of authentication and session events
