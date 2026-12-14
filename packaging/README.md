# Packaging — tms-backend

Standalone `.deb` / `.rpm` packaging for the tms-backend service, built from one
shared staged payload (`dotnet publish --self-contained`) wrapped twice with only
format-specific metadata differing. See `PACKAGING-SETUP.md` at the repository
root for the full guide this tree was created from.

## Build

```sh
dotnet msbuild -t:PackageDeb     # → packaging/dist/tms-backend_<ver>-<rev>_amd64.deb
dotnet msbuild -t:PackageRpm     # → packaging/dist/tms-backend-<ver>-<rev>.x86_64.rpm
dotnet msbuild -t:Package        # both, published once
dotnet msbuild -t:PackageClean   # remove packaging/build and packaging/dist
```

or directly: `./packaging/build.sh deb|rpm|both|publish|clean`
(`VERSION=… REVISION=… RID=linux-arm64 …` as env overrides).

## Layout

```
packaging/
├── package.env            # metadata + install paths (single source of truth)
├── description.txt        # long description shared by both formats
├── build.sh               # publish → stage → package
├── tms-backend.service    # systemd unit
├── tms-backend.env        # site configuration conffile (/etc/tms-backend/)
├── scripts/               # pre/post install + remove maintainer scripts
├── deb/control.in         # Debian control template
└── rpm/tms-backend.spec.in
```

Verify artifacts with `dpkg-deb -I/-c` and `rpm -qip/-qlp`, then install in a
clean VM/container and check `systemctl status tms-backend`.
