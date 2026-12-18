# ZipEasy

7-Zip 공식 엔진의 압축 성능과 쓰기 쉬운 한국어 화면을 합친 Windows 11 x64용 압축 프로그램입니다.

- 실행 파일 하나(`ZipEasy.exe`)로 설치·업데이트·제거
- 7-Zip 26.06 공식 x64 엔진 내장 (별도 설치·다운로드 없음)
- 관리자 권한 불필요, 광고·백그라운드 상주 없음
- 설치 위치: `%LOCALAPPDATA%\Programs\ZipEasy`

## 설치
1. [Releases](https://github.com/chowoon-apps/ZipEasy/releases/latest)에서 `ZipEasy.exe`를 받아 실행합니다. (처음에 "Windows의 PC 보호" 창이 뜨면 [추가 정보] → [실행])
2. [설치] 또는 [업데이트]를 누릅니다.
3. 최초 설치라면 열리는 Windows 기본 앱 화면에서 ZIP, RAR, 7Z 등을 ZipEasy로 선택합니다.

## 업데이트 (0.4.1부터)
ZipEasy 도구 모음의 **[업데이트 확인]**을 누르면 이 저장소의 최신 릴리스를 확인합니다.
새 버전이 있으면 내려받아 SHA256·프로그램 이름·버전을 검사한 뒤 교체하고 다시 시작합니다.
새 버전이 정상 시작하지 못하면 이전 버전으로 되돌립니다. 버튼을 누를 때만 확인하며 PC 정보는 보내지 않습니다.

## 제거
Windows 설정 > 앱 > 설치된 앱 > ZipEasy > 제거 (또는 ZipEasy 환경설정 > 정보 > [ZipEasy 제거])
개인 압축파일과 해제한 파일은 지우지 않습니다.

## 주요 기능
- 알아서 풀기 / 여기에 풀기 / 이름 폴더에 풀기 / 선택 풀기 / 무결성 검사
- 분할 압축(RAR partN, .7z.001, .zip+.z01, .rar+.r00) 구성 파일 표시와 누락 경고
- ZIP / 7Z / TAR 압축, 압축 수준, AES-256 암호, 분할 크기
- 진행률·처리 속도·남은 시간 표시, 작업 취소
- 탐색기 우클릭 메뉴(더 많은 옵션 표시), 기본 앱 연결 상태 표시

## 빌드
- .NET SDK 8 이상, `dotnet build -c Release` → `bin/Release/net48/ZipEasy.exe` (.NET Framework 4.8, x64)
- Windows에서 참조 어셈블리를 찾지 못하면 `nuget.config`의 `<clear />`를 지우고 `Microsoft.NETFramework.ReferenceAssemblies` 패키지를 추가하세요.
- 개발 내역과 검증 범위: [개발-인수인계-0.4.0.md](개발-인수인계-0.4.0.md), 릴리스 방법: [RELEASING.md](RELEASING.md)

## 7-Zip 엔진
`payload/engine`의 7-Zip 26.06은 Igor Pavlov의 공식 배포본(github.com/ip7z/7zip 릴리스 `7z2606-x64.exe`)에서 추출했습니다.
라이선스: GNU LGPL + unRAR 제한 (`payload/engine/License.txt`). 출처와 SHA256: `payload/engine/Source.txt`.

## 상태
0.4.x는 Windows 실기 테스트 전 시험판입니다.
