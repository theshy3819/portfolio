# Usage Monitor — CLI 전용

Windows에서 **Claude CLI와 Codex CLI**의 구독 잔여 한도를 확인하는 작은 WPF 트레이 앱입니다. 별도의 Claude CLI 계정도 추가할 수 있습니다.

## 실행과 화면

Windows x64와 **.NET 10 Desktop Runtime**이 필요합니다. .NET 10 SDK가 있으면 별도 설치가 필요 없습니다.

배포 폴더의 `UsageMonitor.exe`를 실행하세요. 폴더 전체를 보관해야 합니다. 어두운 배경과 파란 **잔여량** 막대를 사용하며 기본 제목 표시줄과 최소화·최대화·닫기 버튼이 없습니다.

- 상단의 빈 영역을 드래그해 이동하고 가장자리를 드래그해 크기를 조절합니다.
- **숨기기**로 트레이에 보관하고, 트레이 메뉴의 **종료**로 완전히 종료합니다.
- **항상 위에**, **잔여량 알림**, 트레이 메뉴의 **Windows 로그인 시 실행**을 지원합니다. 자동 실행은 사용자가 켰을 때만 등록됩니다.
- 오른쪽 위의 겹친 사각형은 현재 사용량 복사 버튼입니다.

## 이전 버전에서 변경된 점

웹·데스크톱 계정 수집, 브라우저 확장, 연결 키, 로컬 웹 수신 서버를 제거했습니다. 새 버전은 시작할 때 기존 설정에서 웹 프로필과 연결 키를 빼고 CLI 계정 및 사용자 옵션을 유지합니다. 기존 웹 캐시는 읽거나 사용하지 않습니다.

이전 앱을 트레이 메뉴에서 종료한 뒤 새 실행 파일을 여세요. 이미 설치한 **Usage Monitor — Claude 웹 연결** 확장은 Chrome/Edge의 확장 관리 화면에서 삭제하고, 확장이 열어둔 사용량 탭도 닫으세요. 새 버전은 확장을 제어하거나 브라우저를 새로고침하지 않습니다.

## CLI 연결

### Claude CLI

**연결 설정 → Claude CLI 연결**을 누릅니다. 현재 `CLAUDE_CONFIG_DIR` 또는 기본 `~/.claude`를 사용합니다. 이전 버전에서 연결했다면 기존 수집기도 새 버전과 호환되므로 그대로 사용할 수 있습니다.

- `settings.json`의 `statusLine`만 변경하며 원본은 같은 폴더의 `settings.json.backup-날짜-식별자`로 먼저 백업합니다.
- 기존 상태줄 명령이 있으면 이어서 실행합니다.
- **Claude에서 다음 응답을 받은 뒤** 표시됩니다. 반영되지 않으면 해당 CLI를 다시 여세요.
- 계정별 여러 세션의 한도를 합산하지 않고, 가장 최근 관측값을 사용합니다.
- 구독 한도가 누락되면 응답 대기로 표시합니다. 컨텍스트 잔여율은 구독 한도와 별도로 표시합니다.
- 기본 설정의 `.claude.json`에서 계정 이메일만 읽으며 `.credentials.json`은 읽지 않습니다.

되돌리려면 백업에 있는 `statusLine` 항목을 현재 `settings.json`에 복원하세요. 전체 백업으로 덮어쓰면 그 뒤의 다른 설정 변경이 사라질 수 있습니다.

### 추가 Claude CLI 계정

**계정 추가**에서 이름을 입력하고, 해당 계정으로 이미 로그인한 별도 Claude 설정 폴더를 선택합니다. 계정마다 `CLAUDE_CONFIG_DIR`을 분리해야 합니다. 앱은 로그인이나 로그아웃을 수행하지 않습니다.

### Codex CLI

설치된 Codex의 기존 로그인을 사용합니다. 공식 `codex app-server`의 `account/read`, `account/rateLimits/read`로 읽기만 합니다. **시작 시 한 번, 이후 2분마다** 조회하며 **새로고침** 버튼으로 즉시 확인할 수 있습니다. 대화나 모델 호출은 생성하지 않습니다.

보조 프로세스는 조회할 때만 실행하고 결과를 받은 뒤 종료합니다. npm으로 설치한 Windows x64 CLI와 PATH의 `codex.exe`를 찾습니다. 실제 한도 기간과 초기화 시각은 서버 응답을 따릅니다. 오류가 발생하면 이전 관측값을 보존하고 다음 주기에 재시도합니다.

## 자원 사용을 줄인 방식

- 브라우저 탭과 웹 수신 서버를 유지하지 않습니다.
- Codex 보조 프로세스는 상주하지 않습니다. 네트워크 조회가 진행되는 동안에만 존재합니다.
- 창이 숨겨져 있을 때 화면을 다시 만들지 않습니다.
- Claude 사용량 파일이 바뀌면 반영하고, 창에 표시하는 남은 시간은 30초마다 갱신합니다.
- Claude가 상태줄을 실행할 때 수집기 프로세스가 잠깐 실행됩니다. AI를 호출해 사용량을 추측하지 않습니다.

메모리 수치는 실행 시간, 표시 여부, Windows의 공유 메모리 계산, 사용하는 CLI 버전에 따라 달라집니다. 특히 작업 집합(Working Set)은 .NET·시스템 공유 페이지도 포함하므로 고유하게 점유한 메모리와 다릅니다. 잠깐의 측정만으로 장기 실행의 최대 사용량을 보장하지 않습니다.

## 수치와 알림

구독 한도는 **잔여 비율**로 표시하며 토큰 개수로 환산하지 않습니다. 관측 후 5분이 지나면 **이전 관측값**으로 표시합니다. 초기화 시각이 지났더라도 새 응답이 없으면 **갱신 대기**로 표시합니다.

알림은 새로운 관측값이 잔여 20%, 10%를 넘어서 내려갈 때 한 번씩 발생합니다. 앱 시작 시 이미 낮은 값에는 알림이 발생하지 않습니다.

## 개인 정보와 저장소

설정, CLI 계정 식별 정보와 최근 사용량은 `%LOCALAPPDATA%\UsageMonitor`에 저장합니다. 앱은 Claude/Codex 인증 토큰을 추출하거나 자체 저장하지 않습니다. Codex 인증은 설치된 CLI가 처리합니다.

소스는 로컬 브랜치에만 보관합니다. GitHub 공개 저장소에 push하면 해당 브랜치도 공개되므로 push하지 않습니다. 개인 설정과 사용량은 소스·배포 압축본에 넣지 않습니다.

## 빌드와 검증

.NET 10 SDK와 Windows가 필요하며 외부 NuGet 패키지는 사용하지 않습니다.

```powershell
dotnet build UsageMonitor.slnx -c Release
dotnet run --project tests/UsageMonitor.Checks -c Release
./build.ps1
```

실제 Codex 연동 검사는 `dotnet run --project tests/UsageMonitor.Checks -c Release -- --live-codex`입니다. 로그인된 계정의 한도만 읽습니다. 검사는 한도 계산, 누락값, 초기화, 임계값 알림, 파일 저장, 설정 백업, CLI 전용 기본값 및 이전 웹 프로필 제거를 다룹니다.

- `UsageMonitor.exe --demo`: 예시 수치로 화면을 표시합니다.
- `UsageMonitor.exe --render-preview 이미지.png`: 사용자 데스크톱 캡처 없이 데모 화면을 렌더링합니다.
- `UsageMonitor.exe --measure-performance 보고서.json`: 독립 설정으로 실제 Codex 한도를 한 번 조회하고, 창 표시 및 숨김 상태의 자원 사용량을 약 40초 측정한 뒤 자동 종료합니다. 다른 실행 인스턴스의 프로세스나 설정은 변경하지 않습니다. 이 진단은 시작 시점의 최대 부하를 측정하지 않습니다.

## 공식 문서

- [Claude statusline](https://code.claude.com/docs/en/statusline)
- [Claude 계정별 설정 분리](https://code.claude.com/docs/en/authentication#log-in-with-multiple-accounts)
- [Codex App Server](https://learn.chatgpt.com/docs/app-server)
