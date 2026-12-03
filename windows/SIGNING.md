# Signing a Windows release

Install the Windows SDK Signing Tools, Inno Setup 6, the .NET SDK, and OpenSSL 3 (included with Git for Windows). Sign in to SimplySign Desktop or connect the token holding the release certificate. Copy the certificate's 40-character thumbprint from the issuer's certificate details. PowerShell accepts a certificate in the current user's or local machine's Personal store.

Run these commands from the repository root in PowerShell. Use the same version for both builds when releasing them together.

```powershell
$version = '1.0.0'
$thumbprint = Read-Host 'Approved release certificate thumbprint'

.\windows\installer\build.ps1 -Version $version -SignerThumbprint $thumbprint
.\windows\PhoneSetup\build.ps1 -Version $version -SignerThumbprint $thumbprint

$installer = ".\windows\installer\bin\signed\KeepTomorrow-$version-setup.exe"
$helper = '.\windows\PhoneSetup\bin\signed\KeepTomorrow-Phone-Setup.exe'
.\scripts\publish-windows.ps1 $installer -SignerThumbprint $thumbprint
.\scripts\publish-windows.ps1 $helper -PhoneSetup -SignerThumbprint $thumbprint
```

SignTool applies SHA-256 Authenticode signatures and RFC 3161 SHA-256 timestamps to the blocker app, service, setup, uninstaller and standalone phone helper. Windows verifies the signature, timestamp and selected certificate. Building without a thumbprint produces local unsigned executables.

The publishing script stages the installer in `dist/windows/v1/` and the helper in `dist/phone-setup/v1/`. It verifies each executable before signing its manifest with the separate Windows Ed25519 update key. Pass `-Key` if that key is stored outside its default location. Each manifest includes the versioned filename, size and SHA-256 digest. Upload the executable and `manifest.sig` first, then `manifest`.
