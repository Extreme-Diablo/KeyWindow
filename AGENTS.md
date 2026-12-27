# 커밋 작성 규칙

이 저장소의 모든 Git 커밋 제목과 본문은 한국어로 작성한다.

## 파일 저장 규칙

- `.editorconfig`와 `.gitattributes`를 따른다. 기본은 BOM 없는 UTF-8과 LF이며, 소스 들여쓰기는 공백 4칸이다.
- Windows PowerShell용 `.ps1`은 BOM이 있는 UTF-8과 LF로 저장한다.
- INPUT 호환 `.ini`는 BOM이 있는 UTF-16 LE와 CRLF를 유지한다. `KeyWindow.state`는 BOM 없는 UTF-8과 CRLF를 사용한다.
