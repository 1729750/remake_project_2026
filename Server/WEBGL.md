# WebGL 대전 모드

기존 ASP.NET Core Oracle 서버는 이미 JSON WebSocket(`/ws`)을 제공한다. 서버 코드나 Windows 통신 프로토콜을 바꾸지 않고 Unity WebGL용 브라우저 WebSocket 어댑터를 추가했다.

## 구현
- Windows/Editor: 기존 `System.Net.WebSockets.ClientWebSocket` 구현 그대로 사용.
- WebGL 플레이어: `OracleWebGlSocket`과 `Assets/Plugins/WebGL/OracleWebSocket.jslib`를 통해 브라우저 WebSocket 사용. 스레드 없는 프레임 기반 연결 제한 시간/수신, 텍스트 메시지 큐, 연결 종료/취소 처리.
- 기존 OracleServerClient의 JSON 메시지, 방 상태, 포트 대체, ping/pong RTT 및 이벤트 흐름을 재사용한다.
- WebGL의 HTTP 진단은 CORS/혼합 콘텐츠 때문에 서버 장애로 오판할 수 있어 별도 브라우저 진단 안내로 대체한다.

## 로컬 검증
1. Unity에서 Web 플랫폼으로 전환하고 Build and Run. `index.html`을 직접 열지 않는다.
2. 브라우저에서 대전 모드 → 방 생성 → 방 코드 표시 확인.
3. 다른 브라우저 탭 또는 Windows 빌드에서 해당 방 코드 참가.
4. 경기 시작, 카드 선택, 턴 타이머, 재접속/방 나가기 확인. 브라우저 F12 → Network → WS에서 핸드셰이크와 JSON 메시지 확인.
5. Windows 빌드에서 기존 서버 연결 및 게임 흐름을 다시 확인.

## HTTPS 배포
- 현재 서버는 `ws://` URL을 제공한다. HTTPS 웹사이트에서는 일반적으로 혼합 콘텐츠 제한 때문에 `wss://` TLS WebSocket 엔드포인트가 필요하다.
- TLS 인증서와 WebSocket 업그레이드를 지원하는 역방향 프록시를 별도 구성한 후, `OracleServerClient.webServerUrls`에 해당 `wss://도메인/ws` 주소를 지정한다.
- WebGL 전용 주소 배열이 비어 있으면 기존 `serverUrls` (7777 및 8080)를 사용한다. 자동 생성되는 클라이언트는 필드의 기본값을 변경해 빌드할 수 있다. Windows/Editor에서는 기존 `serverUrls`만 사용한다.
- 이 브랜치는 기존 Oracle 서버 설정, 방화벽, TLS, 서비스, 운영 배포를 변경하지 않는다.

## 자동 검사
Node.js가 설치된 환경에서 저장소 루트에서 실행:
```sh
node Server/tools/webgl-transport-test.mjs
```
브라우저 WebSocket과 WASM 메모리를 모의하여 송수신, UTF-8 JSON, 여러 연결, 종료, 버퍼 제한, HTTPS 혼합 콘텐츠 처리를 검사한다. 실제 Unity WebGL 빌드 및 Oracle 양단 멀티플레이 검증을 대체하지 않는다.
