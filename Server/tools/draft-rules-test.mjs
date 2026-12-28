// Run against a local server: node tools/draft-rules-test.mjs [ws://localhost:7777/ws]
// Node 22+. Two matches cover timeout, stale round input, empty/small decks and the normal draw.
import assert from "node:assert/strict";

const url = process.argv[2] ?? "ws://localhost:7777/ws";

async function connect() {
  const ws = new WebSocket(url);
  const inbox = [];
  let wake = () => {};
  ws.addEventListener("message", ({ data }) => {
    inbox.push({ ...JSON.parse(data), receivedAt: performance.now() });
    wake();
  });
  await new Promise((resolve, reject) => {
    ws.addEventListener("open", resolve, { once: true });
    ws.addEventListener("error", reject, { once: true });
  });

  async function expect(predicate, ms = 10000) {
    const deadline = performance.now() + ms;
    while (true) {
      const i = inbox.findIndex(predicate);
      if (i >= 0) return inbox.splice(0, i + 1).at(-1);
      const remaining = deadline - performance.now();
      assert.ok(remaining > 0, "Expected message did not arrive");
      await new Promise((resolve) => {
        const timer = setTimeout(resolve, remaining);
        wake = () => { clearTimeout(timer); resolve(); };
      });
      wake = () => {};
    }
  }

  return {
    send: (message) => ws.send(JSON.stringify(message)),
    expect,
    state: (predicate) => expect((m) => m.type === "state" && predicate(m.state)),
    close: () => ws.close(),
  };
}

async function runMatch(aPicks, bPicks, testTimeout = false) {
  const [a, b] = await Promise.all([connect(), connect()]);
  try {
    a.send({ type: "create_room" });
    const { code } = await a.expect((m) => m.type === "room_joined");
    b.send({ type: "join_room", code });
    let [sa, sb] = await Promise.all([a.state((s) => s.round === 1), b.state((s) => s.round === 1)]);
    assert.equal(sa.state.myDeck.length, 0);
    assert.equal(sb.state.myDeck.length, 0);
    assert.ok(sa.state.timeLeft > 4.8 && sa.state.timeLeft <= 5);

    for (let round = 1; round <= sa.state.totalRounds; round++) {
      assert.equal(sa.state.round, round);
      assert.equal(sb.state.round, round);
      if (testTimeout && round === 1) {
        // One player decides promptly; the other does not send any input.
        b.send({ type: "pick", index: 0, round });
        const ack = await b.state((s) => s.round === round && s.picked);
        assert.equal(ack.state.myDeck.length, 1);
      } else if (testTimeout && round === 2) {
        // A pick from the expired round must not affect the new round.
        a.send({ type: "pick", index: 0, round: 1 });
        a.send({ type: "skip", round: 2 });
        const ack = await a.state((s) => s.round === round && s.picked);
        assert.equal(ack.state.myDeck.length, 0, "Stale pick was applied to the next round");
        b.send({ type: "skip", round });
      } else if (testTimeout && round === 3) {
        // Both players idle: neither is allowed to acquire an automatic card.
      } else {
        for (const [client, target] of [[a, aPicks], [b, bPicks]]) {
          client.send(round <= target ? { type: "pick", index: 0, round } : { type: "skip", round });
        }
      }

      if (round === sa.state.totalRounds) break;
      const previous = sa.receivedAt;
      [sa, sb] = await Promise.all([
        a.state((s) => s.phase === "picking" && s.round === round + 1),
        b.state((s) => s.phase === "picking" && s.round === round + 1),
      ]);
      if (testTimeout && round === 1) {
        const elapsed = sa.receivedAt - previous;
        assert.ok(elapsed >= 4500 && elapsed <= 7000, `Timeout was ${elapsed}ms, expected about 5000ms`);
        assert.equal(sa.state.myDeck.length, 0, "Timeout must skip, not add a random card");
      }
      if (testTimeout && round === 3) {
        assert.equal(sa.state.myDeck.length, 0);
        assert.equal(sb.state.myDeck.length, 1);
      }
    }

    const final = await Promise.all([a.state((s) => s.phase === "countdown"), b.state((s) => s.phase === "countdown")]);
    const battle = await Promise.all([a.state((s) => s.phase === "battle"), b.state((s) => s.phase === "battle")]);
    for (const [i, picked] of [aPicks, bPicks].entries()) {
      const deck = final[i].state.myDeck;
      const expected = Math.max(1, picked);
      assert.equal(deck.length, expected, "Deck was padded or did not receive the fallback");
      if (picked === 0) assert.equal(deck[0].name, "attack");
      const me = battle[i].state.me;
      assert.equal(me.hand.length, 4, "Existing hand slot protocol must remain unchanged");
      assert.equal(me.handCount, Math.min(expected, 4));
      assert.equal(me.deckCount, Math.max(0, expected - 4));
      const counts = (names) => names.reduce((m, name) => m.set(name, (m.get(name) ?? 0) + 1), new Map());
      const hand = counts(me.hand.filter((c) => c.id !== 0).map((c) => c.name));
      const selected = counts(deck.map((c) => c.name));
      for (const [name, count] of hand) assert.ok(count <= (selected.get(name) ?? 0), "Unselected/dummy card drawn");
    }
    if (testTimeout) {
      // The only card is in the queue. Drawing with no deck must leave the hand empty.
      const index = battle[0].state.me.hand.findIndex((c) => c.name === "attack" && c.playable);
      assert.ok(index >= 0, "Fallback attack must be playable");
      a.send({ type: "play", index });
      const queued = await a.state((s) => s.phase === "battle" && s.me.queue.length === 1 && s.me.handCount === 0);
      assert.equal(queued.state.me.deckCount, 0);
      const next = await a.state((s) => s.phase === "battle" && s.turn > queued.state.turn);
      assert.equal(next.state.me.handCount, 0, "Empty deck must not generate a dummy card");
    }
    console.log(`OK: ${aPicks}/${bPicks} selected cards, correct final decks and initial hands`);
  } finally {
    a.close();
    b.close();
  }
}

await runMatch(0, 1, true);
await runMatch(4, 5);
console.log("OK: multiplayer draft rules");
