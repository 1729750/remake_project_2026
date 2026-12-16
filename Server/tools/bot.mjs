// 상대 역할 봇: PC 한 대로 멀티플레이를 시험할 때 Unity 반대편에 붙는다.
//
// 사용법 (Node 22+):
//   node bot.mjs              봇이 방을 만들고 코드를 출력 → Unity에서 "방 참가"로 그 코드 입력
//   node bot.mjs ABC123       Unity에서 만든 방(코드 ABC123)에 봇이 참가
//
// 옵션 (환경 변수):
//   BOT_URL=ws://host:port/ws  서버 주소 (기본: 7777 시도 후 안 되면 8080)
//   BOT_NAME=이름              봇 닉네임 (기본 "테스트봇")
//   BOT_STYLE=idle             카드를 내지 않고 가만히 있음 (화면 확인용). 기본은 무작위로 카드 사용
//
// 카드 선택 단계에서는 무작위로 고르고, 전투에서는 낼 수 있는 카드 중 무작위로 낸다.
// 상대가 "다시 하기"를 누르면 봇도 누른다. 상대가 나가도 봇은 방에 남아 같은 코드로 다시 들어올 수 있다.
// Ctrl+C 로 끝낸다.

const code = (process.argv[2] ?? "").trim().toUpperCase();
const name = process.env.BOT_NAME ?? "테스트봇";
const style = process.env.BOT_STYLE ?? "random";
const urls = process.env.BOT_URL
  ? [process.env.BOT_URL]
  : ["ws://161.33.142.112:7777/ws", "ws://161.33.142.112:8080/ws"];

const log = (...args) => console.log(new Date().toTimeString().slice(0, 8), ...args);

function open(url) {
  return new Promise((resolve, reject) => {
    const ws = new WebSocket(url);
    const timer = setTimeout(() => {
      ws.close();
      reject(new Error("시간 초과"));
    }, 5000);
    ws.onopen = () => {
      clearTimeout(timer);
      resolve(ws);
    };
    ws.onerror = () => {
      clearTimeout(timer);
      reject(new Error("연결 실패"));
    };
  });
}

let ws;
for (const url of urls) {
  try {
    ws = await open(url);
    log(`연결됨: ${url}`);
    break;
  } catch (error) {
    log(`${url} → ${error.message}`);
  }
}
if (!ws) {
  log("서버에 연결할 수 없습니다.");
  process.exit(1);
}

const send = (msg) => ws.send(JSON.stringify(msg));
let lastTurn = -1;
let lastPickRound = -1;
let lastPhase = "";
let rematchSent = false;

ws.onclose = (e) => {
  log(`연결 종료 (code ${e.code}${e.reason ? `, ${e.reason}` : ""})`);
  process.exit(0);
};

ws.onmessage = (event) => {
  const msg = JSON.parse(event.data);
  switch (msg.type) {
    case "welcome":
      send({ type: "hello", name });
      send(code ? { type: "join_room", code } : { type: "create_room" });
      break;

    case "room_joined":
      if (code) log(`방 ${msg.code} 참가 완료. 곧 게임이 시작됩니다.`);
      else {
        log("방을 만들었습니다. Unity에서 \"방 참가\"를 누르고 아래 코드를 입력하세요.");
        log(`\n\n        방 코드:  ${msg.code}\n`);
      }
      break;

    case "player_joined":
      log(`상대 입장: ${msg.player?.name}`);
      break;

    case "player_left":
      log("상대가 나갔습니다. 봇은 방에 남아 있습니다 (같은 코드로 다시 참가 가능).");
      lastPhase = "";
      break;

    case "room_ready":
      log("2명 모임 → 게임 시작");
      break;

    case "error":
      log(`서버 오류: ${msg.message}`);
      if (code && /찾을 수 없|가득/.test(msg.message)) process.exit(1);
      break;

    case "state":
      onState(msg.state);
      break;
  }
};

function onState(s) {
  if (s.phase !== lastPhase) {
    lastPhase = s.phase;
    if (s.phase === "picking") {
      lastTurn = -1;
      lastPickRound = -1;
      rematchSent = false;
      log(`카드 선택 단계 (상대: ${s.opponentName})`);
    } else if (s.phase === "countdown") log("카운트다운");
    else if (s.phase === "battle") log("전투 시작");
  }

  if (s.phase === "picking" && !s.picked && s.round !== lastPickRound) {
    lastPickRound = s.round;
    const index = Math.floor(Math.random() * s.offers.length);
    const offer = s.offers[index];
    log(`라운드 ${s.round}/${s.totalRounds}: ${s.offers.map((o) => o.name).join(", ")} → ${offer.name}${offer.offerKind === "enhance" ? " (강화)" : ""}`);
    // 사람이 고르는 것처럼 조금 기다렸다가
    setTimeout(() => send({ type: "pick", index }), 800 + Math.random() * 1500);
  }

  if (s.phase === "battle" && s.turn !== lastTurn) {
    lastTurn = s.turn;
    const me = s.me;
    let action = "대기";
    if (style !== "idle") {
      const playable = me.hand.map((c, i) => [c, i]).filter(([c]) => c.name && c.playable);
      if (playable.length && Math.random() < 0.85) {
        const [card, index] = playable[Math.floor(Math.random() * playable.length)];
        setTimeout(() => send({ type: "play", index }), 200 + Math.random() * 600);
        action = `${card.name} 사용`;
      }
    }
    log(`턴 ${s.turn}: 내 HP ${me.hp}/${me.maxHp} 방어 ${me.defense} 코스트 ${me.cost} | 상대 HP ${s.opponent.hp}/${s.opponent.maxHp} → ${action}`);
  }

  if (s.phase === "finished") {
    if (lastPhase === "finished" && s.opponentRematchRequested && !rematchSent) {
      rematchSent = true;
      log("상대가 다시 하기를 눌러서 봇도 누릅니다.");
      send({ type: "rematch" });
    }
  }

  if (s.phase === "finished" && lastPhase === "finished" && !onState.finishedLogged) {
    onState.finishedLogged = true;
    const result = { win: "봇 승리", lose: "봇 패배 (당신 승리)", draw: "무승부" }[s.result] ?? s.result;
    log(`게임 끝: ${result} (${s.reason})`);
  }
  if (s.phase !== "finished") onState.finishedLogged = false;
}

process.on("SIGINT", () => {
  log("봇 종료");
  try {
    send({ type: "leave_room" });
  } catch {}
  setTimeout(() => process.exit(0), 200);
});
