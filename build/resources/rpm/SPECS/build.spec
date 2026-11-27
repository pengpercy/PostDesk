Name: PostDesk
Version: %_version
Release: 1
Summary: Local-first Cross-Platform API Client
License: MIT
URL: https://github.com/pengpercy/PostDesk
Source: https://github.com/pengpercy/PostDesk/archive/refs/tags/v%_version.tar.gz
Requires: libX11.so.6()(%{__isa_bits}bit)
Requires: libSM.so.6()(%{__isa_bits}bit)
Requires: libicu
Requires: xdg-utils

%define _build_id_links none
%define _binary_payload w9.xzdio

%description
Local-first Cross-Platform API Client with full protocol support and Postman-compatible scripting.

%install
mkdir -p %{buildroot}/opt/PostDesk
mkdir -p %{buildroot}/%{_bindir}
mkdir -p %{buildroot}/usr/share/applications
mkdir -p %{buildroot}/usr/share/icons
cp -r %{_topdir}/../../PostDesk/* %{buildroot}/opt/PostDesk/
ln -rsf %{buildroot}/opt/PostDesk/PostDesk %{buildroot}/%{_bindir}
cp -r %{_topdir}/../_common/applications %{buildroot}/%{_datadir}
cp -r %{_topdir}/../_common/icons %{buildroot}/%{_datadir}
chmod 755 -R %{buildroot}/opt/PostDesk
chmod 755 %{buildroot}/%{_datadir}/applications/PostDesk.desktop

%files
%dir /opt/PostDesk/
/opt/PostDesk/*
/usr/share/applications/PostDesk.desktop
/usr/share/icons/*
%{_bindir}/PostDesk

%changelog
# skip
