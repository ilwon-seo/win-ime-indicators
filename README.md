# win-ime-indicators

Windows 환경에서 **현재 한글/영문 입력 상태와 타이핑 중인 문자**를 실시간으로 시각화해 주는 오픈소스 유틸리티 모음입니다.  
기존 두 저장소(`TaskbarCharBadge` + `koreng`)를 하나의 저장소로 통합했습니다.

- 라이선스: **GNU General Public License v3.0 (GPL-3.0)** — 자세한 내용은 [LICENSE](LICENSE) 참고
- 저장소: <https://github.com/ilwon-seo/win-ime-indicators>

---

## 포함된 도구 비교

| 항목 | [`taskbar-char-badge/`](taskbar-char-badge/) | [`cursor-ime-indicator/`](cursor-ime-indicator/) *(구 `koreng`)* |
| :--- | :--- | :--- |
| **무엇을 보여주나** | **현재 타이핑 중인 1글자** (한글 두벌식 조합 중 포함) + 한/영 배지 + 출처 점 | **현재 한/영 입력 모드** (`한` 파란색 / `A` 주황색) |
| **표시 위치** | **작업표시줄 위** 클릭 통과 플로팅 배지 *(보너스: Stream Deck 버튼 지원)* | **마우스 커서 & 텍스트 커서(Caret)** 바로 옆 |
| **언어 / 런타임** | **C#** (`.NET Framework 4.5+` 기본 내장 / `net8.0-windows` 선택) | **AutoHotkey v2.0+** (`KORENG.ahk`) |
| **대상 OS** | Windows 10 / 11 (AnyCPU) | Windows 11 (64-bit, **25H2 이상**, 최신 Microsoft IME) |
| **입력 감지 방식** | UI Automation 기본 + `WH_KEYBOARD_LL` 두벌식 오토마타 폴백 | Microsoft IME 상태 조회 |
| **비밀번호 마스킹** | 지원 (`IsPassword` 시 `●` 표시 및 버퍼 초기화) | 해당 없음 (한/영 상태만 표시) |
| **커스터마이징** | 크기(`24~256px`), 배경색 12종 + 색상 선택기, 투명도(`0~100%`), 드래그 이동 | 단일 스크립트 (바로 실행) |
| **종료 방법** | 트레이 아이콘 우클릭 → `종료` | `Shift + Esc` 또는 트레이 우클릭 → `종료` |

### 어떤 도구를 쓰면 좋을까?
- **타이핑하는 글자 자체(특히 한글 조합 과정 `ㄱ`→`가`→`각`)**를 작업표시줄이나 Stream Deck에서 크게 확인하고 싶다 → **[`taskbar-char-badge/`](taskbar-char-badge/)**
- **시선을 작업표시줄로 옮기지 않고** 마우스/텍스트 커서 바로 옆에서 한/영 상태만 가볍게 확인하고 싶다 → **[`cursor-ime-indicator/`](cursor-ime-indicator/)**
- 두 도구는 서로 충돌하지 않으므로 **함께 실행**해서 사용할 수도 있습니다.

---

## 빠른 시작

### 1. TaskbarCharBadge (C# 작업표시줄 배지 & Stream Deck 플러그인)
별도 .NET SDK 없이 Windows 기본 내장 `csc.exe`로 바로 빌드됩니다. (외부 NuGet 패키지 없음)

```powershell
cd taskbar-char-badge

# 작업표시줄 배지 빌드 + 스모크 테스트 + 실행
.\build-taskbar.ps1 -Run

# (선택) Stream Deck 플러그인 빌드 + 단위 테스트 (SelfTest.exe)
.\build.ps1
```

자세한 의존성, `.NET SDK` 빌드 방법, 트레이 메뉴 옵션은 [taskbar-char-badge/README.md](taskbar-char-badge/README.md)를 참고하세요.

### 2. Cursor IME Indicator (AutoHotkey v2 한영 상태 표시기)
1. [AutoHotkey v2.0](https://www.autohotkey.com/)을 설치합니다.
2. `cursor-ime-indicator/KORENG.ahk`를 더블 클릭하여 실행합니다.

자세한 사용 환경, 시작프로그램 등록 방법, 종료 단축키는 [cursor-ime-indicator/README.md](cursor-ime-indicator/README.md)를 참고하세요.

---

## 디렉터리 구조

```text
win-ime-indicators/
├── taskbar-char-badge/              # C# 작업표시줄 배지 + Stream Deck 플러그인
│   ├── src/                         # 공용 UIA/두벌식 감지 코어 + Stream Deck 플러그인
│   ├── src-taskbar/                 # 작업표시줄 플로팅 배지 (UpdateLayeredWindow)
│   ├── tests/SelfTest.cs            # 단위 테스트 (두벌식 오토마타·SVG·하이브리드 전환)
│   ├── com.local.currentchar.sdPlugin/
│   ├── build-taskbar.ps1            # csc.exe 빌드 스크립트 (배지)
│   ├── build.ps1                    # csc.exe 빌드 스크립트 (Stream Deck 플러그인)
│   ├── TaskbarCharBadge.csproj
│   ├── StreamDeckCurrentChar.csproj
│   └── README.md
├── cursor-ime-indicator/            # AutoHotkey v2 마우스/캐럿 한영 표시기 (구 koreng)
│   ├── KORENG.ahk
│   └── README.md
├── .gitignore                       # 빌드 산출물(*.exe 등) 제외
├── LICENSE                          # GNU General Public License v3.0
└── README.md
```

---

## 바이너리 배포 안내 (Releases)

이 저장소는 소스 코드만 보관하며 `.exe` 바이너리는 커밋하지 않습니다. 직접 빌드하거나 **GitHub Releases** 페이지를 통해 버전별 실행 파일을 배포·다운로드할 수 있습니다.

## 라이선스

두 도구 모두 **GNU General Public License v3.0 (GPL-3.0)** 라이선스를 따릅니다. 자세한 내용은 [LICENSE](LICENSE) 파일을 참고하세요.
