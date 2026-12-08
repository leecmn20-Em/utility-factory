# Utility Factory

여러 언어로 만든 유틸리티를 한 저장소에서 빌드하고 GitHub Releases로 배포합니다. 툴별 최신 버전과 다운로드 주소는 [registry.json](registry.json)에 있습니다.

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
- `build`에는 `npm`, `python`, `cmake` 중 하나를 지정합니다.
- `runner`의 기본값은 `ubuntu-latest`입니다. Windows용은 `windows-latest`, macOS용은 `macos-latest`를 지정합니다. 툴 하나당 하나의 러너에서 빌드해 ZIP 하나를 게시합니다.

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

### 3. 변경 사항 올리기

소스, 빌드 설정, `tool.json`을 커밋합니다. `dist/`는 CI에서 다시 생성합니다. `main`에 새 `tool.json`이 추가되거나 그 안의 `version`이 바뀌면 새 배포가 시작됩니다.

CI는 `dist/`를 `<이름>.zip`으로 묶어 `<이름>-v<버전>` GitHub Release에 올립니다. 이어서 해당 태그의 `tool.json`을 읽어 `registry.json`을 갱신합니다. 이미 게시한 툴을 다시 배포하려면 `tool.json`에서 버전을 올립니다.
