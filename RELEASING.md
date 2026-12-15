# Release Process

Versioning is using [MinVer](https://github.com/adamralph/minver).
No changes in the code are needed to correctly version this package.

> [!IMPORTANT]
> [GitHub immutable releases](https://docs.github.com/code-security/concepts/supply-chain-security/immutable-releases)
> are enabled for this repository. Release artifacts cannot be changed after
> you publish a release. Follow the internal documentation before publishing
> a release on GitHub.

1. Update the [CHANGELOG.md](CHANGELOG.md) with the new release.

1. Create a pull request on GitHub with the changes described in the changelog.
   - `*scripts*` and `validate-documentation` jobs will fail
     because the release is not published yet.

1. Once the pull request has been merged, create a signed tag for the merged commit.
   You can do this using the following Bash snippet:

   ```bash
   TAG='v{new-version-here}'
   COMMIT='{commit-sha-here}'
   git tag -s -m $TAG $TAG $COMMIT
   git push upstream $TAG
   ```

   After you've pushed the git tag, a `ci` GitHub workflow starts.

1. Update internal repository. Follow internal documentation.

1. Publish a release in GitHub:

   - Use the draft created by the `create-release` job in the `ci` workflow. It
     uses the validated SBOM and its matching release assets from the
     `sbom` CI artifact.
   - Confirm that the `Attest release files` step succeeded.
   - Confirm that `sbom.spdx.json` is attached and listed in `checksums.txt`.
   - Use the [CHANGELOG.md](CHANGELOG.md) content in the description.
   - Ensure that following flags under the are correctly set
      - `Set as a pre-release`
      - `Set as the latest release`

1. Publish the NuGet packages:
    1. Download `Splunk.OpenTelemetry.AutoInstrumentation.*.nupkg` to a local
    directory.
    1. Upload and publish the package to nuget.org.

1. Check that the `operator-docker` image has been published.

1. Ask [o11y-docs team](https://github.com/orgs/splunk/teams/o11y-docs)
    1. to execute [update metadata workflow](https://github.com/splunk/o11y-gdi-metadata/actions/workflows/update-metadata.yaml)
       to update matrix in [o11y-gdi-metadata repository](https://github.com/splunk/o11y-gdi-metadata/tree/main/apm/splunk-otel-dotnet),
    1. to publish necessary updates to the [documentation](https://github.com/splunk/public-o11y-docs),
       including verification of the downloaded PowerShell module before
       `Import-Module` and the `-SkipReleaseVerification` opt-out.
