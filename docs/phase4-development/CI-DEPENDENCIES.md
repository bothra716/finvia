# CI-only dependencies

## SQLite command-line tools

The Windows CI job downloads the SQLite 3.54.1 x64 tools archive,
`sqlite-tools-win-x64-3540100.zip`, from the official SQLite release site:
<https://www.sqlite.org/2026/sqlite-tools-win-x64-3540100.zip>.

Before extraction, CI verifies the archive against the official SQLite download
page's SHA3-256 value:

`e171f3993a992edf076746926dd52b5e2ebfabaee38818e74987e1d8112ab987`

The CLI version is checked after extraction, and the executable is discovered
from the run-local tools directory. It is installed only under the hosted
runner's temporary directory; no executable is committed or included in Finvia
application packages.

SQLite is public domain. The version, archive URL, and digest are published on
the [official download page](https://www.sqlite.org/download.html), and the
licensing statement is at <https://www.sqlite.org/copyright.html>. The CLI
exists in CI to preserve the backup manifest's required `PRAGMA integrity_check`
and `PRAGMA foreign_key_check` validation.
