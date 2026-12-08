# BOM Editor

Windows x64에서 프로젝트 폴더의 UTF-8 CSV와 JSON을 열어 BOM을 편집합니다. 실행하려면 .NET 10 Desktop Runtime x64가 필요합니다.

## 사용

ZIP 내용을 BOM 폴더 아래 `.bom-editor` 폴더에 풀고 `BomEditor.exe`를 실행합니다. 파일 목록에 부모 폴더의 CSV와 JSON이 표시됩니다. 다른 이름의 폴더에 풀었다면 **폴더 열기**로 BOM이 있는 곳을 선택하거나 `BomEditor.exe --folder "C:\Projects\My Project\bom"`으로 실행할 수 있습니다.

- 목록에서 파일을 선택하거나 **새 BOM**을 누릅니다. 새 BOM에는 `품번`, `품명`, `수량`, `비고` 열이 있습니다.
- 셀을 편집하거나, 시작 셀을 선택한 상태에서 `Ctrl+V`로 Excel 범위를 붙여넣습니다. 행이 부족하면 추가됩니다. 셀 안에서 편집 중일 때는 일반 텍스트 붙여넣기가 동작합니다.
- `Ctrl+Z`로 최근 편집을 최대 32개까지 취소할 수 있습니다. `Ctrl+S`는 현재 파일의 형식으로 저장합니다. 원본 파일이 다른 곳에서 변경됐다면 **다른 이름으로 저장**으로 편집 내용을 보관할 수 있습니다.
- **다른 이름으로 저장**의 **파일 형식**에서 CSV 또는 JSON을 선택합니다. 변환 후에는 새 파일에서 작업을 이어갑니다. 원본은 유지되며 실행 취소 기록은 새로 시작합니다.

CSV는 헤더가 있고 행마다 열 개수가 같은 쉼표 구분 표입니다. JSON은 BOM 행 객체의 배열이며, 각 행의 키를 모아 표의 열을 만듭니다. 기존 JSON의 숫자·불리언·객체·배열은 같은 타입의 값으로 편집할 수 있습니다. 값을 지우면 `null`로 저장됩니다. 비어 있는 필드에 텍스트를 입력하면 문자열이 됩니다.

- CSV를 JSON으로 변환하면 `00127` 같은 값과 빈 셀을 문자열로 저장합니다. 열 이름은 고유해야 합니다. 행이 없는 표는 빈 배열 `[]`로 저장됩니다.
- JSON을 CSV로 변환하면 숫자·불리언과 객체·배열은 셀의 텍스트가 됩니다. `null`과 누락된 필드는 빈 셀로 저장됩니다.

## 빌드

Windows에서 .NET 10 SDK로 저장소 루트에서 실행합니다.

```powershell
dotnet publish tools/bom-editor -c Release -r win-x64 --self-contained false -o tools/bom-editor/dist
dotnet run --project tests/bom-editor/BomEditor.Checks.csproj
```
