# PrePoMaxShear 유지보수

- Python 실행은 uv를 사용한다.
- 모델, 해석, 결과 기능의 변경은 GUI, Python API와 MCP를 함께 검토하고, 안내와 회귀 테스트를 갱신한다.
- 원본은 upstream/master, 포크는 origin/master이다. 동기화할 때 작업 트리를 확인하고 별도 브랜치에서 병합한다. 원본 병합과 포크 구조 변경은 서로 다른 커밋으로 남긴다.
- 공통 코드에는 필요한 호출과 분기만 둔다. 전용 로직은 별도 클래스 또는 기존 형식의 *.Radioss.cs, *.OR.cs 등 partial 파일에 둔다. 파일 전체 재포맷은 피한다.
- WinForms 디자이너 생성 파일의 포크 전용 수정은 피하고 초기화 후 확장한다. 번역은 UiText, UiTranslation 및 ko.txt, ja.txt, zh-CN.txt를 활용한다.
- VTK 탐색 명령은 C#과 C++에서 동일한 번호를 사용한다. 포크 명령은 10001부터 할당하고 중복을 확인한다. PMX 저장 형식에 이 번호 규칙을 적용하지 않는다. 기존 PmxKey와 PmxType을 보존하고 원본에서 새로 추가한 키와 겹치는지 확인한다.
- 병합 후 저장소 루트에서 다음 검사를 수행한다. 솔버 테스트에는 로컬 SHEAR_SIM 예제와 내장 또는 외부 솔버가 필요하다. MCP 테스트에는 준비된 Python 런타임과 Debug 설정 파일이 필요하다.

```powershell
dotnet build PrePoMax.sln -p:Platform=x64 -c Debug -p:BundleOpenCourant=true
pwsh -NoProfile -STA -File scripts/Fork.Smoke.ps1
pwsh -NoProfile -File scripts/OpenRadioss.Smoke.ps1 -Output (Join-Path $env:TEMP ([guid]::NewGuid().ToString()))
uv run --no-project scripts/OpenRadioss.Mcp.py
```

## OpenCourant Win64 번들

설정 → 솔버 → OpenRadioss → 솔버 선택에서 내장 또는 외부를 선택한다. 내장 솔버는 단정밀도(SP)가 기본이다. 솔버 정밀도에서 배정밀도(DP)를 선택할 수 있다. Starter와 SMP/MPI Engine의 정밀도가 함께 바뀌며 벤치마크는 정밀도별로 저장한다. 외부는 기존 Starter 경로를 보존하며, 해석 작업에서 별도로 지정한 실행 파일이 있으면 그 경로가 우선한다.

일반 Debug 및 Release 빌드는 솔버를 설치하거나 ZIP을 생성하지 않는다. 이미 준비한 솔버는 그대로 유지한다. 개발용 내장 솔버가 필요할 때만 다음 명령으로 준비한다. Release 폴더를 준비할 때는 Debug를 Release로 바꾼다.

```powershell
dotnet build PrePoMax.sln -c Debug -p:Platform=x64 -p:BundleOpenCourant=true
```

## Windows x64 배포 ZIP 생성

저장소 루트에서 PowerShell 7.4 이상으로 실행한다.

```powershell
pwsh -NoProfile -File scripts/Build-Release.ps1
```

- `artifacts/PrePoMaxShear_v<버전>_win64.zip`과 SHA-256 파일을 만든다. 버전은 `PrePoMax/Globals.cs`의 `ForkVersion`을 따른다. 같은 버전의 ZIP은 검증이 끝나면 교체된다. 자동 업로드는 하지 않는다.
- 임시 폴더에 Release를 빌드하고 OpenCourant와 Intel MPI를 포함한다. 공식 PrePoMax v3.0.2 dev에서 CalculiX, Python, 예제, 도구, 도움말 및 재료 라이브러리를 가져온다. 빌드가 생성한 도움말을 우선하며 개발자의 설정 대신 상대 경로를 담은 새 설정 파일을 만든다.
- PrePoMax 원본 ZIP과 CalculiX 2.22 소스 압축 파일은 `PrePoMax/obj/Distribution/`, OpenCourant는 `PrePoMax/obj/OpenCourant/<태그>/OpenCourant_win64.zip`에 캐시한다. SHA-256 검증에 실패하면 해당 파일을 확인한다. Release 의존성을 이미 복원했다면 `-NoRestore`로 NuGet 복원을 생략할 수 있다.
- 배포 전 ZIP을 쓰기 가능한 폴더에 풀고 `PrePoMaxShear/PrePoMaxShear.exe`를 실행한다. 외부 공개 시 배포한 버전의 소스 제공 및 제3자 라이선스 조건도 확인한다.

배포된 앱은 종료 후 Solver\OpenCourant 폴더 전체를 새 Win64 패키지로 교체한다. exec, extlib, hm_cfg_files와 라이선스 파일을 함께 유지한다. 다음 빌드부터 새 버전을 배포하려면 targets의 OpenCourantTag와 OpenCourantHash를 갱신하고 해당 태그의 LICENSE.md를 확인한다. 깨끗한 출력 폴더에 빌드하고 scripts/OpenRadioss.Smoke.ps1 -Benchmark -Mpi로 호환성을 확인한다.

## MCP 자동화

MCP의 `describe_api`에서 `pmx.radioss`, `pmx.result_views`, `pmx.model.steps.copy_items`를 조회하고 `run_python`으로 실행한다. `read_model`은 솔버 설정과 결과 보기 목록을 포함한다. 설정 변경은 프로그램 전체에 적용되며, 작업에 따로 지정한 실행 파일은 유지된다.

- `pmx.radioss.configure(source='bundled', precision='SP', mode='MPI', count=2)`로 내장 단정밀도와 MPI 2프로세스를 선택한다. 배정밀도는 `DP`를 사용한다.
- `pmx.radioss.benchmark('Shear', plans='1,2,2x1')`로 현재 모델을 측정한다. `pmx.radioss.apply_benchmark('2x1', job='Shear')`로 측정한 조합을 적용하고 `pmx.radioss.estimate('Shear')`로 예상 시간을 초 단위로 조회한다.
- `pmx.jobs.open_results('Shear')` 또는 `pmx.results.open(path_to_A001)`로 결과를 열고 `pmx.result_views.duplicate('stress')`로 보기를 복제한다. 원본 프레임 열기와 보기 변경은 모델 명령 이력과 별도로 처리한다.
- `pmx.model.steps.copy_items('Step-1', 'Step-2', 'boundary_conditions', ['BC-1', 'BC-2'])`는 GUI 붙여넣기와 같은 이름 중복 처리 및 추가 명령을 사용한다.

## OpenRadioss 벤치마크

활성화된 동적 해석 (OpenRadioss) 스텝이 하나인 모델에서 **도구 → 벤치마크**를 연다. 입력값은 쉼표로 구분한다. 예를 들어 `6, 6×1`은 SMP 6스레드와 MPI 6프로세스를 비교한다. 왼쪽은 프로세스 수, 오른쪽은 프로세스당 스레드 수다. 속도 향상은 첫 조합의 초당 증분 수를 기준으로 계산한다.

MPI는 같은 PC에서 Intel MPI와 `engine_win64_impi.exe`로 실행한다. 외부 솔버에 Intel MPI가 포함되어 있지 않으면 다음 명령으로 앱 전용 런타임을 설치할 수 있다.

```powershell
uv pip install --target "$env:LOCALAPPDATA/PrePoMax_OR/IntelMPI" --no-deps impi-rt==2021.20.0
```

결과는 `%LOCALAPPDATA%\PrePoMax_OR\Benchmark`에 저장한다. 측정 결과에서 SMP나 MPI 행을 선택하고 **적용**을 누르면 **설정 → 솔버 → OpenRadioss**에 병렬 방식과 개수가 저장된다. 기본값은 물리 코어 수만큼의 MPI 프로세스다. 다음 해석과 스텝 예상 시간은 이 설정을 사용한다. 초기 증분으로 계산한 예상 시간은 이후 접촉 및 파손에 따라 달라질 수 있다.

솔버 테스트에 `-Benchmark -Mpi`를 추가하면 SMP, MPI, 하이브리드를 검증한다. `-Benchmark -DefaultCombinations`는 이 PC의 기본 조합을 모두 실행한다.

## 모델링 다시 불러오기

**파일 → 모델링 다시 불러오기**에서 STEP, STP 또는 STL을 선택한다. 표에서 행을 선택하면 위쪽 두 등각투상도에서 해당 파트가 파란색으로 강조되고 나머지는 반투명해진다. 선택한 행에 대응 파트가 없는 쪽은 모델 전체가 반투명해진다. 전체 그림을 클릭하면 강조가 해제된다. 전체 그림과 썸네일 모두 Y축이 위를 향하며 외곽선과 보이는 면의 경계를 표시한다. 두 전체 그림은 같은 시점과 배율로 표시하므로 크기와 위치 변화를 비교할 수 있다. 같은 행에 놓인 일반 파트끼리 교체한다. 썸네일 옆 수치는 각 축의 길이이며, 다른 행으로 끌면 해당 열의 두 파트가 바뀐다. 마지막 빈 행에 놓으면 연결을 해제한다. 현재 파트만 남은 행은 유지하고 불러온 파트만 있는 행은 추가한다. 왼쪽 삭제는 기존 파트를 제거하고 오른쪽 삭제는 가져올 파트를 제외한다. 초기화로 자동 연결을 복원할 수 있다.

확인을 누르면 파트 전체를 선택한 영역은 지정한 파트 ID를 그대로 따른다. 접촉 쌍의 마스터와 슬레이브도 각각 이 규칙을 따른다. 면, 모서리, 꼭짓점은 대응 파트 안에서만 다시 연결한다. 삭제한 파트나 사라진 면에 연결된 조건은 다시 선택해야 한다. 기존 메시를 다시 생성하고 모델 트리에서 유효하지 않은 조건을 확인한다. 취소하면 변경을 적용하지 않는다.

## OpenRadioss 결과

해석 작업 폴더에 `파일명-해석이름_output` 폴더 하나를 사용한다. 예를 들어 `SHEAR_SIM.pmxsh`의 `Job1`은 `SHEAR_SIM-Job1_output`에 저장한다. 저장 전에는 파일명 자리에 `Untitled`를 쓴다. 같은 경로에서 다시 실행하거나 모델을 검사하면 기존 입력 덱, 출력 목록, 재시작 파일, 애니메이션, 이력과 solver.log를 정리한다. 이전 결과를 보관하려면 먼저 복사한다. 기존 시간별 폴더는 그대로 유지한다.

해석 모니터의 **결과** 버튼은 마지막 프레임을 연다. **결과 → OpenRadioss 결과 열기**에서 A001 같은 원본 파일을 선택하면 같은 폴더에서 같은 작업 이름을 가진 프레임을 번호순으로 읽고 선택한 프레임부터 표시한다. 솔리드 사면체가 들어 있는 FASTMAGI10 애니메이션과 이 포크가 출력한 /TFILE/4 이력을 지원한다.

- Results 탭은 변위 1배와 PLASTIC_STRAIN의 PEEQ를 기본으로 표시한다. 표면 색은 요소 값을 유지하며, 절점 조회는 인접 요소 평균을 사용한다. 소성 변형률 기본 색상 범위는 0~0.5다.
- 강체 부품은 Parts에서 다시 표시할 수 있다. 시간 애니메이션은 파단면을 매 프레임 재구성하며 프레임 사이를 보간하지 않는다.
- 새 모델과 일반 .pmx 파일은 PMX 모드로 시작한다. OpenRadioss 전용 스텝, 출력 간격 설정, 해석 작업, RTCL, 사용자 지정 C_hard 또는 결과 보기 두 개 이상이 있으면 PMXSH로 전환한다. 해당 항목을 제거한 뒤 파일 → 모드에서 PMX를 선택할 수 있다.
- 원본과 공유할 .pmx 저장 시 PmxOrOnly 필드는 명령 이력에서도 제외한다. 결과 하나는 일반 필드로 저장하며 OR의 보기와 원본 프레임은 선택적 청크에 보관한다. 원본 PrePoMax에서 다시 저장하면 선택적 청크는 유지되지 않는다.
- 호환성 확인은 `uv run scripts/ProjectMode.Mcp.py <원본-빌드-폴더> <A001-경로>`로 실행한다. 원본 빌드에도 Python 런타임이 필요하다.
- 최초 열기에는 A 파일이 필요하다. 프로젝트에 결과를 저장하는 옵션을 켜면 .pmxsh에 원본 프레임도 포함하므로 파일 크기가 커질 수 있다.
- T01에 기록된 전체 에너지와 질량 등은 History Outputs에 표시한다. 강체 반력은 /TH/RBODY가 있는 경우에만 제공하며, 시간별 충격량의 차분으로 계산한다.

Debug x64 빌드 후 SHEAR_SIM 예제로 결과 리더와 UI를 검사한다.

```powershell
$frame = (Get-ChildItem ..\SHEAR_SIM\MRS15_pmxor -Recurse -Filter SHEAR_SIMA001 | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
pwsh -NoProfile -STA -File scripts/RadiossAnimation.Smoke.ps1 -First $frame -ReactionFile ..\SHEAR_SIM\mrs15_ori\SHEAR_SIMT01
dotnet run --project scripts/RadiossResults.Smoke -p:Platform=x64 -- $frame "$env:TEMP/or-integrated.png"
```

### 스텝별 결과 보기

결과 탭 왼쪽 트리 하단의 목록에서 보기를 선택한다. 항목을 우클릭하면 복제, 이름 변경, 삭제 및 시간 동기화 옵션이 나온다. 스텝마다 최소 한 개의 보기를 유지한다. 같은 스텝에서는 기본적으로 시간을 공유한다. 보기 전환 시 현재 카메라를 유지하며 카메라를 보기에 저장하지 않는다.

- 실제 필드와 메시는 기존 ResultsCollection에서 공유한다. FrmMain.ResultViews.cs가 선택과 전환을 처리하고 Controller.ResultViews.cs가 표시 상태를 보관한다.
- 프로젝트에 결과를 포함해 저장하면 result-views/v1 청크에 보기 설정도 저장한다. 기존 프로젝트에서는 결과를 표시할 때 기본 보기를 생성한다.
- 해석이 정상 종료되면 이미 연 작업의 결과를 다시 읽는다. OpenRadioss는 한 번에 활성 동적 스텝 한 개를 내보내므로 작업명과 스텝명으로 기존 결과에 연결한다. 외부 파일을 직접 열면 파일 경로로 구분한다.
- scripts/RadiossResults.Smoke는 실제 A 파일과 두 스텝의 합성 필드를 사용해 보기 전환, 저장, 재해석 및 작업 상태 알림을 검사한다.
