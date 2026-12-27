# 커밋 작성 규칙

이 저장소의 모든 Git 커밋 제목과 본문은 한국어로 작성한다.

## 커밋 전 문서 갱신

- 매번 커밋하기 전에 해당 커밋의 변경 내용을 반영해 `README.md`와 `CHANGELOG.md`를 모두 갱신한다.
- `README.md`에는 현재 기능과 사용법을 설명하고, 버전별 주요 변경 사항은 `CHANGELOG.md`에만 정리한다.
- 커밋 직전에 두 문서의 내용이 실제 변경 사항과 일치하고 두 문서의 수정분이 모두 커밋에 포함되는지 확인한다.

## 파일 저장 규칙

- `.editorconfig`와 `.gitattributes`를 따른다. 기본은 BOM 없는 UTF-8과 LF이며, 소스 들여쓰기는 공백 4칸이다.
- Windows PowerShell용 `.ps1`은 BOM이 있는 UTF-8과 LF로 저장한다.
- INPUT 호환 `.ini`는 BOM이 있는 UTF-16 LE와 CRLF를 유지한다. `KeyWindow.state`는 BOM 없는 UTF-8과 CRLF를 사용한다.
