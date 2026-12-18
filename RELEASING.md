# 릴리스 방법 (업데이트 버튼이 읽는 규칙)

설치된 ZipEasy의 [업데이트 확인]은 `GET https://api.github.com/repos/chowoon-apps/ZipEasy/releases/latest` 를 읽습니다. 아래 규칙을 지켜야 업데이트가 동작합니다.

1. 버전 올리기: `ZipEasy.csproj`의 Version/AssemblyVersion/FileVersion, `Installer.cs`의 `AppInfo.Version`을 같은 값으로.
2. 빌드: `dotnet build -c Release` → `bin/Release/net48/ZipEasy.exe`
3. 릴리스 만들기
   - 태그: `v0.4.2` 형식 (EXE의 AssemblyVersion과 같아야 함, 다르면 업데이트가 거부됨)
   - 첨부 파일: 이름이 정확히 `ZipEasy.exe` 하나
   - 설명(본문)에 `SHA256: <64자리 값>` 줄 포함 (GitHub가 주는 asset digest와 둘 다 있으면 같아야 함)
   - Draft나 Pre-release로 올리면 latest에 잡히지 않음 → 일반 릴리스로
   ```
   gh release create v0.4.2 bin/Release/net48/ZipEasy.exe --repo chowoon-apps/ZipEasy --title "ZipEasy 0.4.2" --notes-file notes.md
   ```
4. 업데이트 흐름(Updater.cs): 확인 → 사용자 승인 → `ZipEasy.exe.download`로 받기 → 크기·SHA256·어셈블리 이름·버전 검사 → 실행 중 EXE를 `ZipEasy.exe.old`로 이름 변경 → 새 EXE 배치 → `ZipEasy.exe --updated <이전PID>` 실행 → 새 버전이 메인 창을 띄우면 이벤트 `Local\ZipEasy.UpdateReady.<PID>` 신호 → 이전 프로세스 종료 → 새 버전이 .old 삭제, 엔진·아이콘·레지스트리(DisplayVersion 등) 갱신. 30초 안에 신호 없이 새 프로세스가 끝나면 이전 버전 복원.

다른 프로그램에 붙일 때는 `Updater.cs`의 Owner/Repo/Asset과 AppInfo(설치 경로·버전)만 바꿉니다.

## 자동 릴리스 (현재 방식)
`.github/workflows/release.yml`: `v0.4.2` 같은 태그를 push하면 GitHub의 Windows 서버가
빌드 → 태그·버전 일치 확인 → `--self-test`(내장 7-Zip으로 ZIP/7Z 압축·목록·검사·해제, 창 생성) → **Draft 릴리스** 생성(본문에 SHA256 자동 추가).
Draft는 업데이트 버튼에 잡히지 않으며, 저장소 주인이 GitHub에서 [Publish release]를 눌러야 배포됩니다.
릴리스 본문은 `release-notes/<태그>.md`에 미리 씁니다. 검사가 실패하면 릴리스가 만들어지지 않습니다.
```
gh workflow run release.yml --repo chowoon-apps/ZipEasy   (또는 GitHub Actions 화면에서 [Run workflow])
```
