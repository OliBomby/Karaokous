Name: karaokous
Version: %{app_version}
Release: 1
Summary: Karaoke player with timed lyrics and guest requests
License: GPL-2.0-or-later
URL: https://github.com/OliBomby/Karaokous
BuildArch: x86_64
# The private .NET runtime must not provide system libraries or be stripped.
AutoReqProv: no
%global __os_install_post %{nil}
%global _binary_payload w6.zstdio
Requires: glibc, libstdc++, libicu, openssl-libs, zlib, fontconfig, libX11, libXext, libICE, libSM, libXrandr, libXi, alsa-lib

%description
Sing solo or in groups, follow the lyrics and let guests queue songs from phones.

%install
mkdir -p "%{buildroot}"
cp -a "%{app_root}/usr" "%{buildroot}/"

%files
/usr/lib/karaokous
/usr/bin/karaokous
/usr/share/applications/karaokous.desktop
/usr/share/icons/hicolor/scalable/apps/karaokous.svg
