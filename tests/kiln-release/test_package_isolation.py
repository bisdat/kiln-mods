"""Offline package verification and real NuGet SDK/package isolation regressions."""
import hashlib
import importlib.util
import io
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest
from unittest.mock import patch
import zipfile
from xml.sax.saxutils import escape

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location("compat", ROOT / "scripts/build-compat.py")
builder = importlib.util.module_from_spec(spec)
spec.loader.exec_module(builder)
VERSION = "0.2.0-dev.32"


def package(name, marker):
    files = {}
    if name == "Kiln.Sdk":
        files["Sdk/Sdk.props"] = f'''<Project>
<Import Project="Sdk.props" Sdk="Microsoft.NET.Sdk" />
<PropertyGroup><TargetFramework>net10.0</TargetFramework><SdkMarker>{marker}</SdkMarker></PropertyGroup>
</Project>'''
        files["Sdk/Sdk.targets"] = f'''<Project>
<ItemGroup><PackageReference Include="Kiln.Api" Version="{VERSION}" /></ItemGroup>
<Import Project="Sdk.targets" Sdk="Microsoft.NET.Sdk" />
<Target Name="VerifyMarkers" AfterTargets="Build">
<WriteLinesToFile File="markers.txt" Lines="$(SdkMarker);$(ApiMarker)" Overwrite="true" />
</Target></Project>'''
    else:
        files["build/Kiln.Api.props"] = f"<Project><PropertyGroup><ApiMarker>{marker}</ApiMarker></PropertyGroup></Project>"
    files[f"{name}.nuspec"] = f'''<package><metadata><id>{name}</id><version>{VERSION}</version>
<authors>fixture</authors><description>Offline test fixture</description></metadata></package>'''
    stream = io.BytesIO()
    with zipfile.ZipFile(stream, "w") as archive:
        for path, contents in files.items():
            archive.writestr(zipfile.ZipInfo(path, date_time=(2026, 1, 1, 0, 0, 0)), contents)
    return stream.getvalue()


def fixtures(marker="final"):
    assets = {f"{name}.{VERSION}.nupkg": package(name, marker) for name in ("Kiln.Sdk", "Kiln.Api")}
    sums = "".join(f"{hashlib.sha256(data).hexdigest()}  {name}\n" for name, data in assets.items()).encode()
    release = builder.resolver.identify_release(
        {"version": VERSION, "tag": "v" + VERSION, "release_target": "a" * 40}, sums)
    return assets, sums, release


class PackageIsolationTests(unittest.TestCase):
    def test_downloaded_beta_bytes_cannot_satisfy_final_checksums(self):
        assets, sums, release = fixtures()
        beta, _, _ = fixtures("beta")
        for substituted in assets:
            def download(url, destination):
                name = url.rsplit("/", 1)[-1]
                return sums if name == "SHA256SUMS" else (beta[name] if name == substituted else assets[name])
            with patch.object(builder, "download", side_effect=download):
                with self.assertRaisesRegex(ValueError, "checksum mismatch"):
                    builder.verify_packages(release, Path("unused"))

    def test_changed_checksums_between_resolution_and_build_are_rejected(self):
        _, sums, _ = fixtures("beta")
        _, _, release = fixtures()
        with patch.object(builder, "download", return_value=sums):
            with self.assertRaisesRegex(ValueError, "changed after SDK resolution"):
                builder.verify_packages(release, Path("unused"))

    def test_isolation_overrides_shared_cache_and_restores_config_on_error(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            config = root / "NuGet.Config"
            config.write_bytes(b"original config\n")
            with patch.object(builder, "ROOT", root), patch.dict(os.environ, {"NUGET_PACKAGES": "stale"}):
                with self.assertRaisesRegex(RuntimeError, "fixture"):
                    with builder.isolated_nuget() as (feed, env):
                        self.assertNotEqual(env["NUGET_PACKAGES"], "stale")
                        self.assertFalse(Path(env["NUGET_PACKAGES"]).exists())
                        self.assertEqual(list(feed.iterdir()), [])
                        raise RuntimeError("fixture")
            self.assertEqual(config.read_bytes(), b"original config\n")
            self.assertFalse(feed.exists())

    def test_failed_build_restores_project_and_nuget_config(self):
        for failed_phase in ("restore", "build", "pack"):
            with self.subTest(phase=failed_phase), tempfile.TemporaryDirectory() as directory:
                root = Path(directory)
                project = root / "SurvivalQoL/SurvivalQoL.csproj"
                project.parent.mkdir()
                original_project = b'<Project Sdk="Kiln.Sdk/0.2.0-dev.31.31">\n</Project>\n'
                project.write_bytes(original_project)
                config = root / "NuGet.Config"
                original_config = b"original NuGet configuration\n"
                config.write_bytes(original_config)
                _, _, release = fixtures()
                (root / ".kiln-release.json").write_text(json.dumps(release))
                phases = []
                caches = []

                def run(*args, **kwargs):
                    if args[:2] == ("git", "rev-parse"):
                        return release["release_target"]
                    if args[0] == "dotnet":
                        phase = "pack" if "-t:KilnPack" in args else args[1]
                        phases.append(phase)
                        self.assertIn("--disable-build-servers", args)
                        self.assertEqual(kwargs["env"]["MSBUILDDISABLENODEREUSE"], "1")
                        self.assertEqual(kwargs["env"]["DOTNET_CLI_USE_MSBUILD_SERVER"], "0")
                        caches.append(kwargs["env"]["NUGET_PACKAGES"])
                        self.assertIn(f'Kiln.Sdk/{VERSION}', project.read_text())
                        self.assertIn("verified-kiln", config.read_text())
                        if phase == failed_phase:
                            raise subprocess.CalledProcessError(1, args, output="fixture failure")
                    return ""

                with patch.object(builder, "ROOT", root), \
                     patch.object(builder, "run", side_effect=run), \
                     patch.object(builder, "verify_packages", return_value=release["official_assets_sha256"]), \
                     patch.dict(os.environ, {"KILN_SDK_VERSION": VERSION,
                                             "KILN_SDK_FINGERPRINT": release["sdk_fingerprint"]}):
                    with self.assertRaises(subprocess.CalledProcessError):
                        builder.build("SurvivalQoL")
                self.assertEqual(phases[-1], failed_phase)
                self.assertEqual(len(set(caches)), 1)
                self.assertFalse(Path(caches[0]).exists())
                self.assertEqual(project.read_bytes(), original_project)
                self.assertEqual(config.read_bytes(), original_config)

    @unittest.skipUnless(shutil.which("dotnet"), "requires .NET 10 SDK")
    def test_real_restore_ignores_seeded_same_version_beta_sdk_and_api(self):
        self.check_real_restore(inherited=False)

    @unittest.skipUnless(shutil.which("dotnet"), "requires .NET 10 SDK")
    def test_real_restore_with_restrictive_inherited_nuget_config(self):
        self.check_real_restore(inherited=True)

    def check_real_restore(self, inherited):
        # No network sources: construct both releases locally, warm a beta
        # global cache using real NuGet, then build final with that cache inherited.
        with tempfile.TemporaryDirectory() as directory:
            parent = Path(directory)
            root = parent / "project"
            root.mkdir()
            if inherited:
                # An exact-ID mapping wins over Kiln.* unless cleared. The
                # missing fallback also makes accidental inheritance observable.
                (parent / "NuGet.Config").write_text(f'''<configuration>
<packageSources><clear /><add key="blocked" value="{escape(str(parent / 'blocked-feed'))}" /></packageSources>
<packageSourceMapping><clear /><packageSource key="blocked">
<package pattern="Kiln.Sdk" /><package pattern="Kiln.Api" />
</packageSource></packageSourceMapping>
<fallbackPackageFolders><clear /><add key="missing" value="{escape(str(parent / 'missing-fallback'))}" /></fallbackPackageFolders>
</configuration>''')
            project = root / "Probe.csproj"
            project.write_text(f'<Project Sdk="Kiln.Sdk/{VERSION}" />')
            config = root / "NuGet.Config"
            beta_feed = root / "beta-feed"
            beta_feed.mkdir()
            assets, _, _ = fixtures("beta")
            for name, data in assets.items():
                (beta_feed / name).write_bytes(data)
            beta_sources = f'<packageSources><clear /><add key="beta" value="{escape(str(beta_feed))}" /></packageSources>'
            config.write_text(f'''<configuration>
{beta_sources}
<packageSourceMapping><clear /><packageSource key="beta"><package pattern="Kiln.*" /></packageSource></packageSourceMapping>
<fallbackPackageFolders><clear /></fallbackPackageFolders>
<disabledPackageSources><clear /></disabledPackageSources>
<auditSources><clear /></auditSources>
</configuration>''')
            original = config.read_bytes()
            env = dict(os.environ, NUGET_PACKAGES=str(root / "stale-packages"),
                       DOTNET_CLI_HOME=str(root / "cli"), DOTNET_NOLOGO="1",
                       NUGET_HTTP_CACHE_PATH=str(root / "http"),
                       NUGET_PLUGINS_CACHE_PATH=str(root / "plugins"),
                       DOTNET_CLI_USE_MSBUILD_SERVER="0", MSBUILDDISABLENODEREUSE="1",
                       DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")

            def invoke(environment, command):
                # Each phase must reload NuGet.Config, even with newer SDKs
                # that otherwise reuse build servers across dotnet invocations.
                return subprocess.run(
                    ["dotnet", command[0], str(project), *command[1:],
                     "--disable-build-servers", "-p:NuGetAudit=false"],
                    cwd=root, env=environment, capture_output=True, text=True,
                )

            if inherited:
                # Negative control proves the restrictive parent is actually
                # loaded and reproduces the old fixture's source-mapping error.
                config.write_text(f"<configuration>{beta_sources}<fallbackPackageFolders><clear /></fallbackPackageFolders></configuration>")
                failed = invoke(env, ("restore", "--force", "--no-http-cache"))
                self.assertNotEqual(failed.returncode, 0)
                self.assertIn("PackageSourceMapping is enabled", failed.stdout + failed.stderr)
                self.assertIn("beta", failed.stdout + failed.stderr)
                config.write_bytes(original)

            def build(environment):
                for command in (("restore", "--force", "--no-http-cache"),
                                ("build", "--no-restore")):
                    result = invoke(environment, command)
                    self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                return (root / "markers.txt").read_text().splitlines()

            self.assertEqual(build(env), ["beta", "beta"])
            with patch.object(builder, "ROOT", root), patch.dict(os.environ, env, clear=True):
                with builder.isolated_nuget() as (feed, isolated_env):
                    # Keep the fixture strictly offline even on assertion failures.
                    config.write_text(config.read_text().replace("https://api.nuget.org/v3/index.json", str(root / "empty-feed")))
                    (root / "empty-feed").mkdir()
                    assets, sums, release = fixtures()
                    def download(url, destination):
                        name = url.rsplit("/", 1)[-1]
                        data = sums if name == "SHA256SUMS" else assets[name]
                        destination.write_bytes(data)
                        return data
                    with patch.object(builder, "download", side_effect=download):
                        builder.verify_packages(release, feed)
                    self.assertEqual(build(isolated_env), ["final", "final"])
                    for name, data in assets.items():
                        package_id = name.split(f".{VERSION}")[0].lower()
                        restored = Path(isolated_env["NUGET_PACKAGES"]) / package_id / VERSION / name.lower()
                        self.assertEqual(restored.read_bytes(), data)
            self.assertEqual(config.read_bytes(), original)


if __name__ == "__main__":
    unittest.main()
