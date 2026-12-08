# Utility Factory

여러 언어로 만든 유틸리티를 한 저장소에서 빌드하고 GitHub Releases로 배포합니다. 툴별 최신 버전과 다운로드 주소는 [registry.json](registry.json)에 있습니다.

## Portal 설치용 레지스트리

Portal의 `emp utility install`은 `main`의 `registry.json`을 읽습니다. 기존 `version`, `description`, `url`에 아래 설치 정보를 추가하는 것이 배포 계약입니다. `installDirectory`, `platform`, `arch`, `entryPoint`, `runtime`은 `tool.json`에 선언하고, 릴리스 태그의 값이 `registry.json`에 반영되도록 구성합니다.

| 필드 | 의미 |
| --- | --- |
| `version` | 릴리스 버전. |
| `description` | 목록과 상세 조회에 표시할 한 줄 설명. |
| `url` | 해당 버전의 ZIP 릴리스 자산에 대한 HTTPS URL. |
| `sha256` | 실제 배포한 ZIP의 SHA-256. 접두사 없는 64자리 16진수이며 설치에 필요합니다. 릴리스 단계에서 확정합니다. |
| `installDirectory` | 두 설치 범위에서 공통으로 쓰는 폴더명 한 개. 예를 들어 `.bom-editor`를 쓸 수 있습니다. 생략하면 `.<name>`을 사용합니다. 도구별 이름은 겹치지 않게 정하고 버전이 바뀌어도 유지합니다. |
| `platform` | 선택 항목. 실행 대상 OS를 Node.js `process.platform` 값으로 적습니다. 예시는 `win32`, `darwin`, `linux`입니다. |
| `arch` | 선택 항목. 실행 대상 아키텍처를 Node.js `process.arch` 값으로 적습니다. 예시는 `x64`, `arm64`입니다. |
| `entryPoint` | 선택 항목. ZIP 루트 기준으로 실행하거나 열 파일의 상대 경로를 적습니다. 중첩 경로에는 `/`를 쓰며, 이 파일을 ZIP에 포함해야 합니다. |
| `runtime` | 선택 항목. 사용자가 준비할 런타임을 사람에게 읽히는 문자열로 적습니다. Portal은 설치 결과에 이 값을 표시합니다. |

공개 전에 최종 ZIP에 `entryPoint`가 들어 있는지 확인하고, 공개된 ZIP과 `sha256`이 일치할 때 레지스트리를 갱신합니다. `build`와 `runner`는 CI용 정보입니다. 실행 대상은 `platform`과 `arch`로 따로 선언합니다. OS나 아키텍처 제한 없이 배포할 수 있으면 해당 필드를 생략합니다.

| 명령 | ZIP을 풀 위치 |
| --- | --- |
| `emp utility install <name>` | `<현재 작업 폴더>/<installDirectory>` |
| `emp utility install -g <name>` | `<현재 사용자의 전역 유틸리티 경로>/<installDirectory>` |

Windows의 전역 유틸리티 경로는 `%LOCALAPPDATA%\emp\utilities`입니다. macOS는 기본적으로 `~/Library/Application Support/emp/utilities`, Linux는 `~/.local/share/emp/utilities`를 사용합니다. Windows 외 환경에서 절대경로인 `XDG_DATA_HOME`을 설정했다면 그 아래 `emp/utilities`를 사용합니다.

ZIP 루트에 도구 파일을 배치합니다. Portal은 설치 폴더 전체를 패키지로 관리하므로 사용자 데이터는 그 밖에 저장합니다. `.emp-install.json`은 Portal의 설치 기록용 파일입니다. Portal은 새 ZIP을 검증하고 압축을 푼 뒤, 같은 도구의 설치 기록이 있는 폴더만 교체합니다.

## 새 툴 추가하기

### 1. 툴 폴더와 배포 정보 작성

`tools/<이름>/`에 소스를 넣고 `tool.json`을 작성합니다. 아래 예시는 Windows용 C 툴입니다.

```json
{
  "name": "my-tool",
  "version": "0.1.0",
  "description": "툴이 하는 일을 한 줄로 설명",
  "build": "cmake",
  "runner": "windows-latest"
}
```

- `name`은 폴더 이름과 같아야 합니다. 영문 소문자 또는 숫자로 시작하고, 이후에는 영문 소문자, 숫자, 점, 하이픈, 밑줄을 사용할 수 있습니다.
- `version`은 배포 버전입니다. `0.1.0`처럼 작성합니다. JS·TS 툴도 릴리스 버전은 이 값으로 정합니다.
- `build`에는 `npm`, `python`, `cmake`, `dotnet` 중 하나를 지정합니다.
- `runner`의 기본값은 `ubuntu-latest`입니다. Windows용은 `windows-latest`, macOS용은 `macos-latest`를 지정합니다. 툴 하나당 하나의 러너에서 빌드해 ZIP 하나를 게시합니다.

#### Portal 설치 정보

Portal로 배포할 툴은 필요한 설치 정보를 `tool.json`에 추가합니다.

- `installDirectory`는 로컬과 전역 설치에 공통으로 쓰는 폴더명입니다. 생략하면 `.<name>`을 사용합니다. 지정할 때는 다른 툴과 겹치지 않는 폴더명 하나를 쓰고 버전이 바뀌어도 유지합니다.
- `platform`과 `arch`는 실행 대상에 제한이 있을 때 지정합니다. 각각 Node.js의 `process.platform`과 `process.arch` 값으로 적습니다. 제한이 없는 항목은 생략합니다.
- `entryPoint`는 ZIP 루트에서 실행하거나 열 파일의 상대 경로입니다. 중첩 경로는 `/`로 구분하고, 지정한 파일이 최종 ZIP에 포함되는지 확인합니다.
- `runtime`은 사용자가 준비해야 할 런타임이 있을 때 적는 안내 문구입니다.

`tool.json`은 빌드와 배포의 입력이고, `registry.json`은 Portal이 읽는 배포 결과입니다. 레지스트리는 `name`을 항목 키로 쓰고 `version`, `description`, 선언된 설치 정보를 해당 항목에 담습니다. `build`와 `runner`는 CI에서 사용합니다. `url`과 `sha256`은 릴리스 때 최종 ZIP을 기준으로 레지스트리에 채웁니다.

### 2. 빌드하고 배포 파일 확인

빌드가 끝나면 `tools/<이름>/dist/`에 사용자가 받을 파일을 모읍니다. ZIP을 풀면 `dist/` 안의 파일이 바로 보이므로 실행 파일뿐 아니라 필요한 리소스와 실행 안내도 함께 넣을 수 있습니다.

#### JS·TS

툴 폴더의 `package.json`에 의존성과 `scripts.build`를 정의합니다. 빌드 결과가 `dist/`에 생성되도록 설정합니다. [hello-tool](tools/hello-tool/package.json)을 예시로 볼 수 있습니다.

새 워크스페이스를 추가하거나 의존성을 바꿨다면 저장소 루트에서 `npm install --package-lock-only`를 실행하고 갱신된 `package-lock.json`을 커밋합니다. CI와 같은 빌드를 확인하려면 Node.js 24에서 저장소 루트 기준으로 다음 명령을 실행합니다.

```sh
npm ci
npm run build --workspace tools/my-tool
```

#### Python

툴 폴더에 `build.py`를 둡니다. 이 스크립트가 필요한 빌드 의존성 준비와 패키징을 수행하고 결과를 `dist/`에 생성하도록 작성합니다. CI는 Python 3.13을 사용합니다. 툴 폴더에서 확인합니다.

```sh
python build.py
```

#### C

툴 폴더의 `CMakeLists.txt`에 빌드 대상과 `install()` 규칙을 정의합니다. 예를 들어 `my-tool` 실행 파일을 ZIP의 최상위 폴더에 넣으려면 `install(TARGETS my-tool RUNTIME DESTINATION .)`을 추가합니다. 툴 폴더에서 확인합니다.

```sh
cmake -S . -B .cache/cmake -DCMAKE_BUILD_TYPE=Release
cmake --build .cache/cmake --config Release
cmake --install .cache/cmake --config Release --prefix dist
```

#### .NET (Windows x64)

`.csproj`를 툴 폴더에 두고 `runner`에 `windows-latest`를 지정합니다. CI는 .NET 10 SDK로 프레임워크 종속 빌드를 만들며, 사용자 PC에는 대상 .NET 런타임이 필요합니다. WPF 예제는 [BOM Editor](tools/bom-editor/README.md)를 참고하세요.

### 3. 변경 사항 올리기

소스, 빌드 설정, `tool.json`을 커밋합니다. `dist/`는 CI에서 다시 생성합니다. `main`에 새 `tool.json`이 추가되거나 그 안의 `version`이 바뀌면 새 배포가 시작됩니다.

CI는 `dist/`를 `<이름>.zip`으로 묶어 `<이름>-v<버전>` GitHub Release에 올립니다. 이어서 해당 태그의 `tool.json`을 읽어 `registry.json`을 갱신합니다. 이미 게시한 툴을 다시 배포하려면 `tool.json`에서 버전을 올립니다.

CI는 게시 전에 ZIP에 선언된 `entryPoint`가 있는지 확인합니다. 레지스트리를 갱신할 때는 공개된 ZIP을 내려받아 SHA-256을 계산하고, GitHub가 제공하는 자산 해시가 있으면 비교합니다. 레지스트리에는 확인한 `sha256`과 릴리스 태그의 설치 정보가 기록됩니다.
