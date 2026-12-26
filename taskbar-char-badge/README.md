# TaskbarCharBadge

Windows 키보드 타이핑 포커스에서 **현재 입력 중인 1글자(한글 두벌식 조합 중 포함)**를 실시간으로 표시하는 초경량 유틸리티입니다.  
작업표시줄 위에 항상 떠 있는 클릭 통과 배지(`TaskbarCharBadge.exe`)와, 같은 감지 엔진을 공유하는 **Elgato Stream Deck 플러그인**(`CurrentCharPlugin.exe`)을 함께 포함하고 있습니다.

- 라이선스: **GNU General Public License v3.0 (GPL-3.0)**
- 저장소: <https://github.com/ilwon-seo/win-ime-indicators/tree/main/taskbar-char-badge>

---

## 주요 기능

### 1. 작업표시줄 플로팅 배지 (`TaskbarCharBadge.exe`)
- **포커스 유지 & 클릭 통과**: `WS_EX_NOACTIVATE` + `WS_EX_TOOLWINDOW` + `WS_EX_TRANSPARENT` 레이어드 창(`UpdateLayeredWindow`)으로 키보드 포커스를 빼앗지 않으며 Alt+Tab 목록에도 나타나지 않습니다.
- **기본 스타일**: 이클립스(Eclipse) 키 바인딩/마우스 클릭 실시간 팝업 톤 (`#424242`, 투명도 `67%`, 순백색 볼드 텍스트)
- **한글 조합 상태 표시**: 조합 중인 글자는 파란 틴트 배경 + 하단 밑줄 바로 구분합니다.
- **보안 입력 보호**: UI Automation의 `IsPassword == true` 창에서는 즉시 `●`로 마스킹하고 내부 조합 버퍼를 초기화합니다.
- **시스템 트레이 우클릭 메뉴**
  - 일시정지 / 다시 시작 *(트레이 아이콘 더블클릭 동일)*
  - 위치 이동 (드래그 허용) ↔ 위치 고정 (클릭 통과)
  - 크기: `32px` / `38px` / `46px` / `64px` / `96px` / `128px` (4K 초대형) 프리셋 + `±8px` 미세 조절 (`24px` ~ `256px`, DPI 자동 반영)
  - 배경색: 이클립스 팝업(`#424242`) 포함 프리셋 12종 + Windows 색상 선택기(`직접 선택...`) — 밝은 배경 선택 시 글자색 자동 반전
  - 배경 투명도: `100%` / `92%` / `75%` / `67%` / `50%` / `25%` / `0%`
  - 전체화면 자동 숨김 / 한·영 배지 표시 / 출처 점 표시 (`초록=UIA`, `노랑=두벌식 훅 폴백`) / 기본 위치 초기화 / 종료
- **설정 자동 저장**: `%APPDATA%\TaskbarCharBadge\settings.ini`

### 2. Stream Deck 플러그인 (`com.local.currentchar.sdPlugin`)
- 외부 NuGet 없이 구현한 Stream Deck SDK v2 WebSocket 클라이언트
- 144×144 동적 SVG(UTF-8 Base64 Data URI) 렌더링 — 한글/전각(`80px`)과 영문(`90px`) 폭 자동 보정
- `--console` 단독 실행 모드로 스트림덱 하드웨어 없이도 입력 감지 결과를 콘솔에서 확인 가능

---

## 동작 구조 (하이브리드 감지)

```text
[ Windows 포커스 입력창 ]
        │
        ├─ ① UI Automation (기본, 전용 STA 스레드)
        │     TextPattern (커서 앞 1글자 / TSF 단일 문자 조합 선택)
        │       └─ 미지원 시 ValuePattern (읽기 전용 제외)
        │     IsPassword == true → 즉시 ● 마스킹 + 훅 버퍼 초기화
        │
        └─ ② 저수준 키보드 훅 + 두벌식 오토마타 (폴백)
              WH_KEYBOARD_LL 비차단 큐 + ImmGetDefaultIMEWnd / IMC_GETCONVERSIONMODE
              초성·중성·종성 조합, 겹모음·겹받침 조합/분리, 백스페이스 역분해
```

- 포커스 변경, 단축키(`Ctrl`/`Alt`/`Win`), 비밀번호 창 진입, UIA 지원 앱 복귀 시 폴백 조합 버퍼를 즉시 초기화합니다.
- `WH_KEYBOARD_LL` 콜백 내부에서는 이벤트를 큐에 적재하고 즉시 리턴하므로 타이핑 지연이나 `LowLevelHooksTimeout` 문제를 방지합니다.

---

## 의존성 및 실행 환경

외부 NuGet 패키지, 서드파티 DLL, Node.js, Python 등은 **일절 사용하지 않습니다.**

| 항목 | 요구사항 / 비고 |
| :--- | :--- |
| **운영체제** | Windows 10 / 11 전용 (macOS / Linux 미지원 — Win32 API, UI Automation, IMM32, `UpdateLayeredWindow`에 직접 의존) |
| **CPU 아키텍처** | `AnyCPU` (MSIL) — x64 / ARM64 Windows에서 실행 가능 |
| **런타임 (실행 시)** | **.NET Framework 4.5 이상** (Windows 10/11 기본 내장; Windows 7/8은 .NET Framework 4.8 별도 설치 필요) |
| **빌드 도구 (방법 A: 권장)** | Windows 기본 내장 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` + PowerShell (`pwsh` 또는 `powershell.exe`) — **별도 .NET SDK 설치 불필요** |
| **빌드 도구 (방법 B: 선택)** | .NET SDK 8.0+ 또는 Visual Studio 2022 (`net48;net8.0-windows` 멀티 타겟 `.csproj` 제공) |
| **C# 언어 호환성** | `csc.exe` 호환을 위해 전체 소스는 **C# 5 문법**으로 작성되어 있음 |
| **시스템 어셈블리** | `UIAutomationClient.dll`, `UIAutomationTypes.dll`, `WindowsBase.dll`, `System.Drawing.dll`, `System.Windows.Forms.dll` *(Stream Deck 빌드 시 `System.Web.Extensions.dll`, `System.Net.Http.dll` 추가)* |
| **네이티브 Win32 DLL** | `user32.dll`, `gdi32.dll`, `kernel32.dll`, `imm32.dll` (Windows 기본 시스템 DLL) |
| **외부 패키지 (NuGet 등)** | **없음 (0개)** |
| **폰트** | `Malgun Gothic` (맑은 고딕, Windows 10/11 기본 탑재; 미설치 환경에서는 시스템 대체 폰트 사용) |
| **Stream Deck 소프트웨어** | Stream Deck 플러그인 사용 시에만 Elgato Stream Deck **6.0+** 필요 (`TaskbarCharBadge.exe` 단독 실행 시 불필요) |

### 실행 시 주의사항 (권한 / 백신 / IME)
- **관리자 권한 창 (UIPI)**: 일반 권한으로 실행하면 관리자 권한 앱(예: 관리자 터미널)의 UIA/키 입력을 Windows 보안 정책상 읽을 수 없습니다. 해당 창까지 감지하려면 관리자 권한으로 실행해야 합니다.
- **SmartScreen / 백신 오탐 가능성**: 코드 서명이 없는 직접 빌드 `.exe`이고 `WH_KEYBOARD_LL` 글로벌 키보드 훅을 사용하므로, 내려받은 바이너리에서 Windows SmartScreen 경고나 일부 백신 오탐이 발생할 수 있습니다. 가급적 본 저장소의 소스로 직접 빌드해 사용하는 것을 권장합니다.
- **한/영 상태 조회**: `ImmGetDefaultIMEWnd` + `WM_IME_CONTROL(IMC_GETCONVERSIONMODE)` 조회는 일부 최신 TSF 앱에서 실제 입력 상태와 잠시 어긋날 수 있습니다. UIA 지원 앱에서는 실제 입력된 문자가 우선 표시됩니다.
- **보안/안티치트 프로그램**: 일부 게임·금융 보안 모듈은 `WH_KEYBOARD_LL` 훅을 차단하거나 감지할 수 있습니다.

---

## 빌드 방법

### 방법 A: Windows 내장 `csc.exe`로 바로 빌드 (SDK 설치 불필요)

PowerShell에서 저장소 루트 폴더로 이동한 뒤 실행합니다.

```powershell
# 1) 작업표시줄 배지 빌드 + 스모크 테스트
.\build-taskbar.ps1

# 빌드 완료 후 바로 실행
.\build-taskbar.ps1 -Run

# 2) (선택) Stream Deck 플러그인 빌드 + 단위 테스트 (SelfTest.exe)
.\build.ps1

# 빌드 후 %APPDATA%\Elgato\StreamDeck\Plugins\ 로 바로 설치
.\build.ps1 -Install
```

> 기본 Windows PowerShell에서 실행 정책 경고가 뜨면 `powershell -ExecutionPolicy Bypass -File .\build-taskbar.ps1` 형태로 실행하세요.

산출물 위치:
- `build\TaskbarCharBadge.exe` — 단일 실행 파일 (복사해 단독 실행 가능)
- `build\SelfTest.exe` — 두벌식 오토마타·SVG·하이브리드 전환 단위 테스트
- `com.local.currentchar.sdPlugin\` — Stream Deck 플러그인 번들 폴더

### 방법 B: .NET SDK / Visual Studio로 빌드

.NET SDK가 설치된 환경에서는 제공된 `.csproj` 파일로도 빌드할 수 있습니다.

```powershell
# 작업표시줄 배지 (.NET Framework 4.8 또는 .NET 8 Windows)
dotnet build TaskbarCharBadge.csproj -c Release -f net48
dotnet build TaskbarCharBadge.csproj -c Release -f net8.0-windows

# Stream Deck 플러그인
dotnet build StreamDeckCurrentChar.csproj -c Release -f net48
dotnet build StreamDeckCurrentChar.csproj -c Release -f net8.0-windows
```

### 테스트 / 진단 실행

```powershell
# 작업표시줄 배지 스모크 테스트 (렌더링·좌표·설정 왕복·색상 대비)
.\build\TaskbarCharBadge.exe --smoke-test

# 두벌식 오토마타 및 하이브리드 추적기 단위 테스트
.\build\SelfTest.exe

# Stream Deck 없이 콘솔에서 실시간 입력 감지 출처([UIA-Text] / [UIA-Val] / [Hook-2B]) 확인
.\com.local.currentchar.sdPlugin\CurrentCharPlugin.exe --console
```

---

## 디렉터리 구조

```text
TaskbarCharBadge/
├── src/                              # 공용 입력 감지 코어 + Stream Deck 플러그인
│   ├── Models.cs                     # CharDisplayState 등 공용 모델
│   ├── HangulComposer.cs             # 두벌식 한글 오토마타 / 그래핌·전각 판별
│   ├── UiaCharMonitor.cs             # UI Automation 모니터링 (STA 스레드)
│   ├── KeyboardHookFallback.cs       # WH_KEYBOARD_LL 훅 + IME 한/영 모드 조회
│   ├── HybridCharTracker.cs          # UIA 우선 + 두벌식 훅 폴백 통합 조율기
│   ├── SvgKeyRenderer.cs             # Stream Deck용 144x144 동적 SVG 렌더러
│   ├── StreamDeckClient.cs           # Stream Deck SDK v2 WebSocket 클라이언트
│   └── Program.cs                    # Stream Deck / --console 진입점
├── src-taskbar/                      # 작업표시줄 플로팅 배지 앱
│   ├── BadgeConfig.cs                # settings.ini 로드/저장 및 HEX 검증
│   ├── BadgeRenderer.cs              # 32비트 premultiplied ARGB 비트맵 렌더러
│   ├── TaskbarBadgeForm.cs           # UpdateLayeredWindow 클릭 통과 TopMost 창
│   └── Program.cs                    # 단일 인스턴스 / 트레이 메뉴 / --smoke-test
├── tests/
│   └── SelfTest.cs                   # 핵심 로직 단위 테스트
├── com.local.currentchar.sdPlugin/
│   ├── manifest.json                 # Stream Deck 플러그인 매니페스트
│   └── images/                       # 아이콘 PNG (build.ps1로 재생성 가능)
├── build-taskbar.ps1                 # csc.exe 기반 작업표시줄 배지 빌드 스크립트
├── build.ps1                         # csc.exe 기반 Stream Deck 플러그인 빌드 스크립트
├── TaskbarCharBadge.csproj           # .NET SDK / Visual Studio 프로젝트 (배지)
├── StreamDeckCurrentChar.csproj      # .NET SDK / Visual Studio 프로젝트 (플러그인)
├── LICENSE                           # GNU General Public License v3.0
└── README.md
```

---

## 라이선스

이 프로젝트는 **GNU General Public License v3.0 (GPL-3.0)** 라이선스로 배포됩니다. 자세한 내용은 [LICENSE](../LICENSE) 파일을 참고하세요.
