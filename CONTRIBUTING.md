# Contributing to SecureRemoteConnect

Thank you for your interest in contributing! This document provides guidelines for contributing to the project.

## Getting Started

### Prerequisites

- Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Git

### Building

```powershell
git clone https://github.com/your-org/SecureRemoteConnect.git
cd SecureRemoteConnect
dotnet build
```

### Running Locally

```powershell
cd src/SecureRemoteConnect.Agent
dotnet run
```

Then open `https://localhost:8443` in your browser.

## How to Contribute

### Reporting Issues

- Use GitHub Issues to report bugs or request features
- Include steps to reproduce, expected vs actual behavior, and your environment details
- For security vulnerabilities, please report privately (see [SECURITY.md](SECURITY.md))

### Pull Requests

1. Fork the repository
2. Create a feature branch (`git checkout -b feature/my-feature`)
3. Make your changes
4. Ensure the project builds without errors (`dotnet build`)
5. Commit your changes with a descriptive message
6. Push to your fork and open a Pull Request

### Code Style

- Follow existing code conventions in the project
- Use file-scoped namespaces
- Use C# 12 features where appropriate
- Keep methods focused and files organized by concern

### Security Requirements

This project is designed for CMMC/FIPS environments. All contributions must:

- **Use only FIPS 140-2 approved cryptographic algorithms** (AES, SHA-256/384/512, RSA-2048+, ECDSA P-256/P-384, PBKDF2)
- **Never use** MD5, SHA-1, RC4, DES, 3DES, or `*Managed` crypto classes
- **Use `System.Security.Cryptography`** classes only (they delegate to Windows CNG)
- **Never disable TLS verification** or allow protocols below TLS 1.2
- **Log security-relevant events** with the `AUDIT:` prefix for SIEM compatibility

### Areas for Contribution

- H.264/WebCodecs video encoding for better bandwidth efficiency
- Audio forwarding
- Multi-user support
- Automated certificate management (ACME/Let's Encrypt)
- Improved Chromebook keyboard layout detection
- Performance profiling and optimization
- Unit and integration tests
- Documentation improvements

## License

By contributing, you agree that your contributions will be licensed under the [MIT License](LICENSE).
