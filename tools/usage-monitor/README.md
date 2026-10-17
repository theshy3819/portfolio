# 모아 사용량 — 수동 조회

Claude CLI와 Codex의 남은 구독 한도를 **필요할 때 직접 새로고침**하는 Windows 앱입니다. 바탕화면의 **모아 사용량** 바로가기로 열 수 있습니다.

## 사용법

1. `UsageMonitor.exe` 또는 바탕화면 바로가기를 실행합니다.
2. 처음에는 마지막으로 확인한 기록을 표시합니다. 앱을 여는 것만으로 서버 조회를 하지 않습니다.
3. **새로고침**을 누르면 Claude CLI와 Codex 계정의 사용량을 각각 한 번 조회합니다.
4. **닫기**를 누르면 프로그램이 완전히 종료됩니다. 상단 빈 영역을 드래그해 이동하고 창 가장자리로 크기를 조절합니다.

자동 조회, 파일 감시, 상태줄 수집기, 임계값 알림, 트레이 상주, Windows 자동 시작 기능을 제거했습니다. 창이 닫혀 있을 때는 앱 프로세스나 보조 프로세스가 남지 않습니다. 실행 중인 조회는 닫을 때 취소하고 보조 프로세스도 종료합니다.

## CLI 계정

### Claude CLI

기존 `CLAUDE_CONFIG_DIR` 또는 `~/.claude`의 로그인으로 수동 조회합니다. **계정 추가**에서 별도 계정의 Claude 설정 폴더를 선택할 수 있습니다. 계정마다 CLI 설정 폴더를 분리해야 합니다.

새로고침할 때만 해당 폴더의 `.credentials.json`에 있는 기존 OAuth access token을 메모리에서 읽어 Anthropic의 고정된 `https://api.anthropic.com/api/oauth/usage` 주소에 사용합니다. 토큰을 복사 저장하거나 출력하지 않으며 로그인·로그아웃·토큰 갱신을 수행하지 않습니다. 리다이렉트를 따라가지 않습니다.

이 주소는 Claude CLI에 사용되는 내부 사용량 조회 인터페이스로, 공개된 안정적 외부 연동 계약이 아닙니다. 서비스 변경이나 권한·조회 제한에 따라 사용할 수 없을 수 있습니다. API 키 과금 계정은 지원하지 않습니다. **401/403은 CLI 로그인 확인**, **429는 서버 조회 제한**으로 안내합니다. 429 응답 뒤에는 재시도 시간 또는 최소 1분 동안 재요청을 막습니다. 자동 재시도는 하지 않습니다.

조회가 실패하면 이전 기록과 마지막 확인 시각을 유지하고 오류를 함께 보여줍니다. 예전 기록을 새 조회 결과처럼 표시하지 않습니다. Claude CLI를 정상 사용 중이어도 사용량 조회 서버의 별도 제한 때문에 429가 발생할 수 있습니다.

### Codex

설치된 Codex CLI의 `account/read`, `account/rateLimits/read`를 사용해 읽기만 합니다. **새로고침할 때만** `codex app-server`가 잠깐 실행되고 조회가 끝나면 종료합니다. 대화나 모델 호출을 생성하지 않습니다. npm Windows x64 설치 및 PATH의 `codex.exe`를 찾습니다.

## 이전 자동 수집기 정리

새 버전은 기존 설정의 알림·웹 연결 설정을 제거하고, Claude 설정에 자신이 등록했던 `UsageMonitor.Bridge` 상태줄 명령을 해제합니다. 수정 전 `settings.json.backup-날짜-식별자`로 백업하고, 원래 사용자 상태줄 명령이 저장되어 있으면 그것을 복원합니다. 다른 Claude 설정은 보존합니다. 자신이 등록한 Windows 자동 실행 항목도 제거합니다.

과거 버전의 앱이 실행 중이라면 종료해야 합니다. 웹 연결 확장을 설치했다면 Chrome/Edge에서 해당 확장과 사용량 전용 탭도 제거할 수 있습니다. 새 앱에는 브라우저 연결 기능이 없습니다.

## 수치의 의미

퍼센트와 막대는 **남은 구독 한도**이며 토큰 개수로 환산하지 않습니다. 계정 전체 한도이므로 세션별 값을 더하지 않습니다. 초기화 시각이 지났지만 새 조회가 없으면 **갱신 대기**로 표시합니다. 5분 지난 기록은 **이전 관측값**으로 구분합니다. 표시는 수동 새로고침할 때 업데이트됩니다.

## 아이콘

사용자가 제공한 `moa-2.png`의 캐릭터를 ImageGen 내장 편집 도구로 투명 배경 추출했습니다. 주변 배경·바닥 그림자·장식만 제거하고 원래 캐릭터와 파란 머리 장식을 보존하도록 요청했습니다. PNG의 알파를 유지해 16/24/32/48/64/128/256 크기의 Windows ICO로 변환했습니다.

- `src/UsageMonitor.App/Assets/moa.png`: 투명 캐릭터 이미지
- `src/UsageMonitor.App/Assets/moa.ico`: 앱 및 바탕화면 바로가기 아이콘
- `아이콘 제작.txt`: 사용한 편집 프롬프트

## 저장 위치와 요구 사항

Windows x64와 .NET 10 Desktop Runtime이 필요합니다. .NET 10 SDK가 설치돼 있으면 바로 실행할 수 있습니다. 배포 폴더 전체를 보관하세요.

설정과 마지막 확인 결과는 `%LOCALAPPDATA%\UsageMonitor`에 저장합니다. 로그인 토큰은 앱 저장소·배포 폴더·소스에 저장하지 않습니다. 소스는 기존 로컬 브랜치에만 보관하며 GitHub에는 push하지 않습니다.

## 개발과 검증

외부 NuGet 패키지는 사용하지 않습니다.

```powershell
dotnet build UsageMonitor.slnx -c Release
dotnet run --project tests/UsageMonitor.Checks -c Release
./build.ps1
```

`--live-codex`를 검사 프로그램에 전달하면 실제 Codex 한도를 읽습니다. Claude 조회는 HTTP 응답 모형으로 파싱·인증 사용·429 대기 처리를 검사합니다. 실제 서버 응답이 제한 중인 경우에는 성공으로 취급하지 않습니다.

`UsageMonitor.exe --demo`는 예시 화면을 표시합니다. `--render-preview 이미지.png`는 데스크톱 캡처 없이 화면을 렌더링합니다. `--verify-close`는 창 닫기 후 프로세스 종료를 검증하며, `--cleanup-legacy`는 화면을 열지 않고 이전 자동 수집 설정만 정리합니다. 이 옵션들은 평상시 실행에서 동작하지 않습니다.

## 참고

- [Codex App Server](https://learn.chatgpt.com/docs/app-server)
- [Claude CLI](https://code.claude.com/docs/en/cli-reference)
- [Claude 사용량 조회 제한 보고](https://github.com/anthropics/claude-code/issues/31021)
