# BOM Editor

Windows x64에서 프로젝트 폴더의 UTF-8 CSV를 열어 BOM을 편집합니다. 실행하려면 .NET 10 Desktop Runtime x64가 필요합니다.

## 사용

ZIP 내용을 BOM 폴더 아래 `.bom-editor` 폴더에 풀고 `BomEditor.exe`를 실행합니다. 파일 목록에 부모 폴더의 CSV가 표시됩니다. 다른 이름의 폴더에 풀었다면 **폴더 열기**로 BOM이 있는 곳을 선택하거나 `BomEditor.exe --folder "C:\Projects\My Project\bom"`으로 실행할 수 있습니다.

- 목록에서 CSV를 선택하거나 **새 BOM**을 누릅니다. 새 BOM에는 `품번`, `품명`, `수량`, `비고` 열이 있습니다.
- 셀을 편집하거나, 시작 셀을 선택한 상태에서 `Ctrl+V`로 Excel 범위를 붙여넣습니다. 행이 부족하면 추가됩니다. 셀 안에서 편집 중일 때는 일반 텍스트 붙여넣기가 동작합니다.
- `Ctrl+Z`로 최근 편집을 최대 32개까지 취소할 수 있습니다. `Ctrl+S`로 CSV를 저장합니다. 원본 파일이 다른 곳에서 변경됐다면 **다른 이름으로 저장**으로 편집 내용을 보관할 수 있습니다.

이 버전은 헤더가 있고 행마다 열 개수가 같은 쉼표 구분 UTF-8 CSV를 지원합니다.

## 빌드

Windows에서 .NET 10 SDK로 저장소 루트에서 실행합니다.

```powershell
dotnet publish tools/bom-editor -c Release -r win-x64 --self-contained false -o tools/bom-editor/dist
dotnet run --project tests/bom-editor/BomEditor.Checks.csproj
```
