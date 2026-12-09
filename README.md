# AI Skill Manager (WPF Desktop)

로컬 PC에 설치된 여러 AI 코딩 에이전트의 스킬(`SKILL.md`)을 **브라우저 없이 순수 Windows 데스크톱 창(WPF)**에서 한눈에 스캔하고 안전하게 제어하는 스킬 매니저입니다.

## 주요 기능

- **다중 AI 에이전트 전역(`~/`) · 프로젝트 로컬 통합 스캔**
  - Universal (`.agents/skills`)
  - Claude Code (`.claude/skills`)
  - Cursor (`.cursor/skills`)
  - Windsurf (`.codeium/windsurf/skills`, `.windsurf/skills`)
  - Gemini CLI / Antigravity (`.gemini/skills`, `.gemini/antigravity/skills`)
  - OpenAI Codex (`.codex/skills`)
  - 네이티브 폴더 선택 대화상자로 로컬 프로젝트 폴더를 여러 개 등록/제거 가능
- **메타데이터 · 토큰 · 용량 대시보드**
  - `SKILL.md` YAML 프론트매터 및 본문 요약 자동 파싱(이름, 설명, 작성자/출처, 최종 수정일, 폴더 용량, 한글/영문 혼합 보정 예상 토큰 수)
  - **카드 뷰 / 테이블 뷰** 전환, 실시간 검색, 범위(전역/로컬)·에이전트·활성 상태 필터, **다크/라이트 테마** 지원
- **원본 손상 없는 에이전트별 활성화/비활성화**
  - Windows에서는 관리자 권한 없이 동작하는 **Directory Junction**을 우선 사용하고, 필요 시 `symlink` → 매니페스트 기반 **안전 폴더 동기화(Copy Sync)**로 자동 폴백합니다. (macOS/Linux는 `symlink` 우선)
  - 원본 스킬 폴더가 특정 에이전트 경로에 직접 위치한 상태에서 비활성화할 경우, 삭제하지 않고 `~/.ai-skill-manager/vault/`로 안전하게 보관합니다.
- **스킬 내부 세부 규칙 선택적 ON/OFF & 원본 복원**
  - `SKILL.md`의 마크다운 섹션(`##`)을 개별 토글 스위치로 ON/OFF 가능 (비활성화된 규칙은 `<!-- ai-skill-manager:disabled ... ai-skill-manager:end -->` 주석으로 감싸 컨텍스트 토큰 절약)
  - 최초 수정 전 원본 `SKILL.md`를 `~/.ai-skill-manager/originals/`에 자동 백업하여 언제든 **1클릭 원본 복원** 가능
  - 스킬 폴더 내 하위 파일(`references/`, `scripts/`, `rules/` 등)도 삭제 없이 `.disabled` 토글 지원

---

## 폴더 구조

```text
AI_Skill_Manager/
├── AI_Skill_Manager.slnx                # .NET 10 솔루션 파일
├── README.md                            # 실행 방법 및 구조 안내
├── src/
│   ├── SkillManager.Core/               # 크로스 플랫폼 핵심 엔진 (net10.0)
│   │   ├── Config/
│   │   │   └── AgentRegistry.cs         # OS별 에이전트 전역/로컬 경로 및 Vault 경로 정의
│   │   ├── Models/
│   │   │   ├── AgentDefinition.cs       # 에이전트 정의 및 연결 상태 모델
│   │   │   ├── SkillModels.cs           # 스킬 메타데이터, 세부 규칙 섹션, 하위 파일 모델
│   │   │   └── AppSettings.cs           # 사용자 설정 및 등록 워크스페이스 모델
│   │   └── Services/
│   │       ├── SkillScanner.cs          # 전역/로컬/Vault 스캔 및 링크 중복 병합
│   │       ├── SkillMarkdownParser.cs   # YAML 프론트매터, 섹션 파서, 주석 마커 토글, 토큰 추정
│   │       ├── SkillLinkService.cs      # Junction/Symlink/폴더 동기화, Vault 보관, 원본 백업/복원
│   │       └── SettingsStore.cs         # ~/.ai-skill-manager/settings.json 저장소
│   └── SkillManager.Wpf/                # Windows 네이티브 WPF 데스크톱 UI (net10.0-windows)
│       ├── app.manifest                 # PerMonitorV2 고해상도 DPI 지원
│       ├── App.xaml / App.xaml.cs       # 전역 예외 처리 및 다크/라이트 테마 전환
│       ├── MainWindow.xaml(.cs)         # 3단 대시보드 (좌측 필터 · 중앙 목록 · 우측 상세/편집)
│       ├── Themes/
│       │   ├── ColorsDark.xaml          # 다크 모드 시맨틱 컬러 토큰
│       │   ├── ColorsLight.xaml         # 라이트 모드 시맨틱 컬러 토큰
│       │   └── Styles.xaml              # 토글 스위치, 카드, 테이블, 버튼 XAML 스타일
│       ├── Infrastructure/
│       │   ├── Mvvm.cs                  # ObservableObject, RelayCommand, AsyncRelayCommand
│       │   └── Converters.cs            # IValueConverter 모음
│       └── ViewModels/
│           ├── MainViewModel.cs         # 스캔, 필터링, KPI 집계, 테마/워크스페이스 제어
│           └── SkillItemViewModel.cs    # 개별 스킬·에이전트 토글·세부 규칙 ViewModel
└── tests/
    └── SkillManager.Core.Tests/         # 파서·스캐너·링크/Vault/복원 자동화 테스트
```

---

## 실행 방법

### 요구 사항
- Windows 10 / 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download) (`Microsoft.WindowsDesktop.App` 포함)

### 1) 로컬 WPF 앱 바로 실행
```powershell
dotnet run --project src\SkillManager.Wpf\SkillManager.Wpf.csproj
```

### 2) 빌드 후 독립 실행 파일(`.exe`)로 실행
```powershell
dotnet build AI_Skill_Manager.slnx -c Release
.\src\SkillManager.Wpf\bin\Release\net10.0-windows\AI_Skill_Manager.exe
```

### 3) 핵심 엔진 테스트 실행
```powershell
dotnet run --project tests\SkillManager.Core.Tests\SkillManager.Core.Tests.csproj
```

---

## 단축키
- `F5` 또는 `Ctrl + R`: 전역/로컬 스킬 다시 스캔
- `Ctrl + S`: `SKILL.md 편집` 탭의 변경사항 저장

## 매니저 내부 저장 경로
- `~/.ai-skill-manager/settings.json` — 등록한 프로젝트 폴더 및 테마/뷰 설정
- `~/.ai-skill-manager/vault/` — 원본 손상 없이 비활성화된 스킬의 안전 보관소
- `~/.ai-skill-manager/originals/` — 최초 수정 전 `SKILL.md` 원본 스냅샷 백업
