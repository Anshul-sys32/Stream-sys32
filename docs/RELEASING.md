# Build, publish and update Stream-sys32

## Version source

The root `VERSION` file is the single version source for Windows and Android. Use three numeric components (0–999 each), without leading zeroes. Android derives a strictly increasing versionCode when versions increase; Windows embeds the same version in its assembly. Always increase the version for a new stable release.

Ordinary pushes and pull requests run the existing build and smoke-test CI. A push of a matching `vMAJOR.MINOR.PATCH` tag additionally triggers the stable release pipeline. No new release is published unless the tag, version, tests, builds and APK signature checks succeed.

## One-time Android release signing setup

Use the existing release signing key if there is one. Never replace it for the same application ID. If the app has only been installed as a debug build, create a dedicated release key outside the repository. For example, on Linux with JDK 17:

```bash
mkdir -p ~/.local/share/stream-sys32-signing
chmod 700 ~/.local/share/stream-sys32-signing
keytool -genkeypair -v -storetype PKCS12 -keystore ~/.local/share/stream-sys32-signing/release.p12 -alias stream-sys32 -keyalg RSA -keysize 3072 -validity 10000
```

Back up the key and password securely; do not commit them. For PKCS12 use the same password for the key and store. In GitHub repository Settings → Secrets and variables → Actions, add these repository secrets:

- `ANDROID_KEYSTORE_BASE64`: base64 of the binary release keystore (not a path). With an authenticated GitHub CLI: `base64 -w0 ~/.local/share/stream-sys32-signing/release.p12 | gh secret set ANDROID_KEYSTORE_BASE64 -R Anshul-sys32/Stream-sys32`.
- `ANDROID_KEYSTORE_PASSWORD`: keystore password.
- `ANDROID_KEY_ALIAS`: key alias (e.g. stream-sys32).
- `ANDROID_KEY_PASSWORD`: private key password.

Do not share the passwords in chat or store them in scripts, Gradle files or environment files tracked by Git. The workflow requires the secrets, signs the release APK in a private temporary directory and verifies its signature before publishing. Existing debug-signed installs cannot be upgraded by a differently signed APK: a one-time uninstall/reinstall may be necessary and can erase local app data. Subsequent releases signed with the same certificate and higher versionCode can update in place.

## Publish a new version

Example from an up-to-date main checkout, assuming 0.1.1 is newer than every published stable version:

```bash
git pull --ff-only origin main
printf '0.1.1\n' > VERSION
git add VERSION
git commit -m "Release v0.1.1"
git push origin main
git tag -a v0.1.1 -m "Stream-sys32 v0.1.1"
git push origin v0.1.1
```

Watch [Actions](https://github.com/Anshul-sys32/Stream-sys32/actions). After both platform jobs pass, the publishing job creates a draft GitHub Release with these assets, then marks it public and latest:

- `Stream-sys32-Windows-x64.zip` (framework-dependent; .NET 8 Desktop Runtime and FFmpeg are still required).
- `Stream-sys32-Android.apk` (release-signed).
- `SHA256SUMS.txt` (integrity checks for both packages).

Never move a published version tag, overwrite its binaries or reuse a version. If a failed publish leaves a draft, inspect it and delete only the incomplete draft before retrying; do not delete a published release.

## Update an installed application

- Windows: Profiles → Check for updates.
- Android: Settings → About Stream-sys32 → Check for updates.

Each action performs an explicit, asynchronous HTTPS request to the public GitHub latest-release API, compares the installed version numerically and requires the matching platform asset. Drafts, prereleases, malformed tags and missing assets are not offered as updates. No polling, background downloading or automatic execution is performed. The user can open the official release page to download and install the package. Do not install an update during an active streaming session.

The Windows release is a ZIP, not an installer or an in-place updater. Close Stream-sys32 and extract the new ZIP to a fresh folder. Android installation is handled by the system package installer; the user may need to permit their browser to install APKs. Verify checksums if transferring packages manually; Android enforces signature compatibility during updates.

## Validation

The build workflow runs normal CI without release secrets. The tagged pipeline must be tested using a real release key and a deliberate version tag before claiming end-to-end publishing works. Test from an older installed version, verify newer release detection, try an offline check, and confirm same-certificate Android upgrades. Do not publish a test build as a stable release merely to exercise CI.

The release pipeline also requires an Android API 35 emulator instrumentation run of the actual relay certificate and TLS handshake implementation, including rejection of a wrong pin. No release is published when the runtime check fails. Emulator validation does not replace physical hotspot/Windows interoperability testing.

## Official Google desktop OAuth client

Set the Actions repository secret `GOOGLE_OAUTH_CLIENT_JSON` to the downloaded Google Cloud **Desktop app** client JSON. The Windows release job validates its installed-client ID and client secret, writes a minimal temporary JSON outside the checkout, embeds it as a named assembly resource during publishing, verifies the resource is present and matches the supplied configuration, and removes the temporary file. The release fails if the secret is missing or invalid. Normal PR/source builds do not receive this secret and can use their own client JSON. Do not print the config or include it in source control.

Desktop clients are public OAuth clients: the embedded client ID and client secret are extractable from the distributed binary. The Actions secret protects the source copy and build input, not the installed-app credential from users of the official binary. Never use web-client credentials, service-account private keys, user access/refresh tokens, or other confidential secrets here. User authorization still requires browser consent, random state and PKCE. Google consent testing/production status and API quota are controlled in Google Cloud. OAuth access tokens are not built into packages.
