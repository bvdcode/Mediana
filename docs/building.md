# Build, test and publish

[Documentation](README.md)

Run these commands from the repository root. The [release workflow](../.github/workflows/publish-release.yml) defines the CI jobs and platform matrix.

- [Build and test](#build-and-test)
- [Native AOT](#native-aot)
- [Validation](#validation)
- [Packing](#packing)
- [Publishing](#publishing)
- [License headers](#license-headers)

## Build and test

Install a .NET 11 SDK. The repository accepts newer .NET 11 feature bands.

Library packages require .NET 11. Native CLI downloads include their runtime.
On x64, both require an x86-64-v2 processor, including SSE4.2 and POPCNT.
See the [.NET 11 migration and performance results](dotnet11.md).

```sh
dotnet tool restore
PACKAGE_VERSION=$(dotnet gitversion --show-variable MajorMinorPatch)
dotnet restore Mediana.slnx
dotnet build Mediana.slnx -c Release --no-restore -p:Version="$PACKAGE_VERSION"
dotnet test Mediana.slnx -c Release --no-build --no-restore
dotnet run --project tests/Mediana.NativeTests -c Release --no-build --no-restore
dotnet format Mediana.slnx --verify-no-changes --no-restore
dotnet run --project samples/Mediana.Sample -c Release --no-build -- --self-test
dotnet run --project tools/Mediana.Cli -c Release --no-build -- probe mp4 tests/Mediana.Tests/Data/Mp4/avc-aac.mp4
dotnet run --project tools/Mediana.Cli -c Release --no-build -- cover mp4 tests/Mediana.Tests/Data/Metadata/covers.m4a artifacts/cover.png --index 0
dotnet run --project tools/Mediana.Cli -c Release --no-build -- audio decode tests/Mediana.Tests/Data/Wave/s24-surround.wav artifacts/surround.pcm --stream 0
dotnet run --project tools/Mediana.Cli -c Release --no-build -- audio resample tests/Mediana.Tests/Data/Wave/s16-stereo.wav artifacts/mono-400.s16le --stream 0 --sample-rate 400 --gains 0.5 0.5
dotnet run --project tools/Mediana.Cli -c Release --no-build -- video preview tests/Mediana.Tests/Data/Mp4/avc-weighted.mp4 artifacts/preview.png --stream 0 --time-ms 250 --width 100 --height 100
dotnet run --project tools/Mediana.Cli -c Release --no-build -- video preview tests/Mediana.Tests/Data/Mp4/avc-weighted-rotated.mp4 artifacts/preview-rotated.png --stream 0 --time-ms 0 --width 100 --height 100
dotnet run --project tools/Mediana.Cli -c Release --no-build -- video preview tests/Mediana.Tests/Data/Mp4/avc-cabac-intra.mp4 artifacts/preview-cabac.png --stream 0 --time-ms 450 --width 100 --height 100
dotnet run --project tools/Mediana.Cli -c Release --no-build -- video preview tests/Mediana.Tests/Data/Mp4/avc-cabac-p2.mp4 artifacts/preview-cabac-p.png --stream 0 --time-ms 450 --width 100 --height 100
dotnet run --project tools/Mediana.Cli -c Release --no-build -- video preview tests/Mediana.Tests/Data/Mp4/avc-cavlc-8x8-weighted.mp4 artifacts/preview-high-cavlc.png --stream 0 --time-ms 450 --width 100 --height 100
dotnet run --project tools/Mediana.Cli -c Release --no-build -- video preview tests/Mediana.Tests/Data/Mp4/avc-cabac-8x8-2.mp4 artifacts/preview-high-cabac.png --stream 0 --time-ms 450 --width 100 --height 100
```

The self-test decodes a generated 2×2 RGBA packet through the codec protocol, resizes
it to 1×1, checks the red output pixel and exact time conversion, then verifies
that all leased buffer bytes have been released. It does not open a video file.

The preview command takes input, an output path, video stream index, target
`--time-ms` in the media timeline, `--width` and `--height`. In this example,
it selects the first frame at or after 250 ms (300 ms) and writes a 100×49 sRGB PNG
with square pixels. The output directory must exist. Existing outputs follow the CLI overwrite policy;
a request beyond the last frame fails without creating an image.
The rotated fixture writes 49×100 after applying its display matrix and SAR.
The CABAC intra fixture selects 600 ms for a request at 450 ms and writes 100×49.
The CABAC P fixture selects 500 ms for the same request and writes 100×49.
The High CAVLC and CABAC 8x8 fixtures select 500 ms and write 100×50.

## Native AOT

Publish and execute on Linux x64:

```sh
dotnet publish tools/Mediana.Cli -c Release -r linux-x64 -m:1 -p:IlcSingleThreaded=true -p:Version="$PACKAGE_VERSION" -o artifacts/native/linux-x64
./artifacts/native/linux-x64/Mediana.Cli --help
./artifacts/native/linux-x64/Mediana.Cli probe mp4 tests/Mediana.Tests/Data/Mp4/avc-aac.mp4
./artifacts/native/linux-x64/Mediana.Cli audio decode tests/Mediana.Tests/Data/Wave/s16-stereo.wav artifacts/audio-native.pcm --stream 0
./artifacts/native/linux-x64/Mediana.Cli video preview tests/Mediana.Tests/Data/Mp4/avc-weighted.mp4 artifacts/preview-native.png --stream 0 --time-ms 250 --width 100 --height 100
dotnet publish tests/Mediana.NativeTests -c Release -r linux-x64 -m:1 -p:IlcSingleThreaded=true -p:Version="$PACKAGE_VERSION" -o artifacts/native-tests/linux-x64
./artifacts/native-tests/linux-x64/Mediana.NativeTests
```

Native AOT requires the platform build toolchain. The resulting executable targets
one OS/architecture and still uses standard OS runtime facilities.
See the [.NET Native AOT prerequisites](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/).

Mediana.NativeTests executes internal H.264 CAVLC/CABAC I/P/B reconstruction and public MediaEngine
video sessions. Each path compares all visible YUV samples in 85 CAVLC pictures
with the checked-in references. Public sessions also compare six CABAC intra pictures and 96 CABAC I/P pictures
and verify timing, cropping,
sample aspect ratio and allocation release. Its fixture loading and comparison code
is shared with the unit tests. Indexed video seeking is checked against six
independent YUV sequences, including backward targets, EOF restart and retained
frames. The native checks also compare SDR conversion with
an independent sRGB reference and decode a square-pixel PNG preview to verify every
sample, CRC, color tag and pixel aspect ratio, including the rotated MP4 fixture.
Internal CABAC decision, bypass and termination arithmetic is checked against a
separate arbitrary-precision interval writer that shares the normative probability
constants. These arithmetic components and checks are adapted from the MIT-licensed
[Heic.NET](https://github.com/bvdcode/Heic.NET), with H.264 context initialization
and bit reading. Internal checks also compare 227 I-slice contexts at every 8-bit
quantizer with a separate initialization reference and read the beginning of a
real CABAC IDR. P-slice initialization is checked for 252 contexts, all 52 quantizers
and all three initialization selections; the first real non-skipped P partition
matches an independent macroblock trace. The shared residual reader is checked
against exact intervals with I and all P initialization selections.
Internal P-slice syntax checks cover skip flags, all 30 permitted macroblock types,
the four sub-macroblock types, reference indices and signed motion differences,
including unary/Exp-Golomb boundaries and invalid precision/reference limits.
Real I/P slice headers match an independent header trace.
Internal CABAC reconstruction also matches seven independent filtered YUV pictures,
including mixed 4x4/16x16 intra prediction, cropping and nonzero deblocking offsets.
The public decoder reconstructs supported CABAC I/P/B pictures, including weighted
prediction, multiple references and per-partition motion differences. Four complete
CABAC I/P sequences match 54 independent YUV pictures with all three cabac_init_idc
selections, mixed intra/inter prediction and cropped storage.
Eight-bit CAVLC and CABAC support 8x8 intra prediction/transforms; all nine
directional prediction modes match explicit independent vectors. Three High CABAC
sequences match 42 additional complete I/P pictures with actual intra/inter 8x8
use. The 34 progressive 8x8 contexts match all 7072 normative initial states;
residual intervals exercise every scan position, signs and large magnitudes.
CAVLC B reconstruction covers all macroblock and sub-macroblock types, spatial and
temporal direct prediction, both reference lists and deblocking. Two real sequences
verify all 36 reordered pictures and selected B-picture PNG previews. Five CABAC
sequences verify another 98 complete pictures, including all three initialization
selections, actual B-picture 8x8 transforms, spatial/temporal direct, reference B
pictures, public presentation timing and selected B-picture PNG previews.
B-specific contexts match all 2496 normative initial states; exact intervals
exercise all 49 macroblock types, 13 sub-macroblock types and independent L0/L1
reference-index and motion-difference state. Broader slice support remains open.
Unsupported or damaged pictures fault the session
and release pending output; reset or disposal is required. Unused bits
in the arithmetic terminal byte are discarded; following zero words are checked.
This decoder is not a complete bitstream conformance validator.
Seven complete WAVE sequences also match independent PCM references through public
audio sessions with a 16 KiB media-buffer budget, including unsigned/signed integers,
both float precisions and six-channel speaker order. Returned audio frames retain
their storage after session disposal. CI is configured to build and run both native
executables on Linux, Windows and macOS.

## Validation

The automated tests exercise signed time conversion, overflow, shared-buffer
ownership, concurrent releases, allocation limits, video strides and subsampling,
PCM layouts, non-seekable short reads, probe replay, registration conflicts,
unsupported configurations, delayed and multiple codec outputs, EOF, cancellation
during I/O, invalid codec states and cleanup. Real MP4/MOV fixtures compare every
packet's data hash, size, timestamps, duration and sync flag with independent
reference results. Corrupted tables, truncated input and resource limits are checked.

The Native AOT sample has been built and executed locally on Linux x64.
The workflow defines build, formatting, tests and native publication/execution on
Linux, Windows and macOS. Other platform results depend on those CI runs.
The native sample covers the generated-frame pipeline, reading all packets from
the two original MP4/MOV fixtures, an MP4-to-PNG preview, WAVE/AAC/FLAC PCM export and resampling.
The separate native tests
also verify internal and public decoding of 85 CAVLC reference pictures and
six CABAC intra pictures, 96 additional CABAC I/P pictures and 98 CABAC I/P/B pictures,
SDR conversion, decoded PNG pixels, complete WAVE/AAC/FLAC references, FLAC waveform data and audio resampling. Each future
format also requires an executable AOT integration test.

## Packing

```sh
dotnet pack Mediana.slnx -c Release --no-build --no-restore -p:Version="$PACKAGE_VERSION" -o artifacts/packages
```

The library projects depend at runtime only on .NET and other Mediana projects.
Build analyzers and test tools are development dependencies.
The release workflow packs the [library modules](packages.md). Application and test projects are excluded.
Installing `Mediana` brings in the shared contracts, I/O, execution and processing
modules. Add concrete containers, codecs, image and document adapters, drawing,
or HLS as needed. All packages use the same computed release version.

The release checks restore the complete media test application from the newly
built packages, reject unresolved or project-based dependencies, publish it with
Native AOT and execute its reference tests. This checks package resources and
transitive dependencies as well as compilation. Packages are published only by
the release workflow described below.

## Publishing

GitVersion computes the version from Git history and release tags using
[GitVersion.yml](../GitVersion.yml). All library packages use the same computed version
for both compilation and packing. Ordinary releases advance the patch version;
minor and major changes require an explicit versioning decision.

Pushes to main and pull requests run build, formatting, tests and Native AOT checks
on Linux x64, Windows x64 and macOS ARM64. Successful builds upload standalone
executables, optional archives and SHA-256 checksums as workflow artifacts.

After all checks pass, pushes to main and manual workflow runs from main publish
the same validated packages to NuGet.org and GitHub Packages, and symbols to
NuGet.org. Pull requests only validate. The GitHub release is created after both
registries succeed. Its downloads contain the tested native executables, archives
and checksums; NuGet packages are available from the registries.

The release action uses the push's final commit message as its description.
The message should summarize the milestone's changes and relevant validation.
No separate release-description generator or manually maintained changelog is
required.

Authentication uses [NuGet Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing).
Set the NUGET_USER repository variable to the NuGet profile username. Configure
the matching NuGet policy for repository bvdcode/Mediana, workflow file
publish-release.yml, environment nuget, and package patterns Mediana and Mediana.*
with permission to push new packages and versions.
GitHub Packages uses the workflow's `GITHUB_TOKEN` with `packages: write` and the
feed `https://nuget.pkg.github.com/bvdcode/index.json`. Each package is linked to
this repository through its `RepositoryUrl`. GitHub package visibility must be
checked after the first publication; newly created packages default to private.

Re-running a partially completed publication skips existing package versions and
GitHub releases. Package IDs become assigned after successful publication.

## License headers

[MIT](../LICENSE).

Apply source license headers with `dotnet run --file UpdateLicense.cs -- .`.
Validate them without editing files with
`dotnet run --file UpdateLicense.cs -- . --check`; the build workflow runs this check.
The updater skips generated files and build-output directories.
