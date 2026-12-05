#!/usr/bin/env bash
# Chạy kiểm thử app mobile CV ERP trên Ubuntu (hoặc WSL Ubuntu).
#
#   bash mobile/tool/test-ubuntu.sh          # analyze + unit/widget test (logic dùng chung Android + iOS)
#   bash mobile/tool/test-ubuntu.sh --apk    # thêm build APK debug (cần Android SDK + JDK 17)
#
# iOS: Ubuntu KHÔNG build được iOS (Apple chỉ cho build bằng Xcode trên macOS). Bản iOS được build tự động
# trên runner macOS của GitHub Actions (workflow "Mobile") → tải artifact cverp-ios-simulator-app.
set -euo pipefail

FLUTTER_VERSION="3.38.7"
cd "$(dirname "$0")/.."

if ! command -v flutter >/dev/null 2>&1; then
  cat <<EOF
Chưa có Flutter trong PATH. Cài một trong hai cách (miễn phí):
  sudo snap install flutter --classic
hoặc
  sudo apt-get install -y git curl unzip xz-utils zip libglu1-mesa
  git clone --depth 1 --branch ${FLUTTER_VERSION} https://github.com/flutter/flutter.git ~/flutter
  export PATH="\$HOME/flutter/bin:\$PATH"
Sau đó chạy lại script này.
EOF
  exit 1
fi

installed="$(flutter --version --machine 2>/dev/null | sed -n 's/.*"frameworkVersion": *"\([^"]*\)".*/\1/p')"
echo "Flutter ${installed:-?} (CI dùng ${FLUTTER_VERSION})"

flutter config --no-analytics >/dev/null 2>&1 || true
flutter pub get
flutter analyze
flutter test --reporter expanded

if [[ "${1:-}" == "--apk" ]]; then
  flutter build apk --debug
  echo "APK: $(pwd)/build/app/outputs/flutter-apk/app-debug.apk"
fi

echo "OK — mọi test đã qua."
