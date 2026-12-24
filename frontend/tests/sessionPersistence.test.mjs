import { test } from "node:test";
import assert from "node:assert/strict";
import { SessionClient, ApiError, SessionEndedError, SessionStorageError, OfflineError, createMemoryStore } from "../src/services/sessionClient.ts";

const tokens = n => ({ accessToken: "AT" + n, refreshToken: "RT" + n, expiresIn: 900 });
const unauthorized = () => new ApiError(401, "Unauthorized");
const deferred = () => {
  let resolve, reject;
  const promise = new Promise((a, b) => { resolve = a; reject = b; });
  return { promise, resolve, reject };
};

test("startup without a stored token makes no API request", async () => {
  const client = new SessionClient(async () => assert.fail("unexpected API request"), () => {});
  assert.equal(await client.restore(), false);
});

test("new client restores via refresh, saves only RT, and uses fresh AT", async () => {
  const store = createMemoryStore();
  const first = new SessionClient(async () => assert.fail("unexpected API"), () => {}, Date.now, store);
  await first.start(tokens(1));
  assert.equal(await store.read(), "RT1");
  const calls = [];
  const restarted = new SessionClient(async (path, method, body, token) => {
    calls.push(path);
    if (path === "/auth/refresh") {
      assert.equal(body.refreshToken, "RT1");
      assert.equal(await store.read(), null);
      return tokens(2);
    }
    assert.equal(token, "AT2");
    return "ok";
  }, () => assert.fail("unexpected logout"), Date.now, store);
  assert.equal(await restarted.restore(), true);
  assert.equal(await store.read(), "RT2");
  assert.equal(await restarted.request("/subscriptions"), "ok");
  assert.deepEqual(calls, ["/auth/refresh", "/subscriptions"]);
});

test("concurrent restores share one rotation and do not expose an old RT during dispatch", async () => {
  const store = createMemoryStore();
  await store.write("RT1");
  const sent = deferred(), response = deferred();
  let count = 0;
  const client = new SessionClient(async () => {
    count++;
    sent.resolve();
    return response.promise;
  }, () => {}, Date.now, store);
  const a = client.restore(), b = client.restore();
  await sent.promise;
  assert.equal(count, 1);
  assert.equal(await store.read(), null);
  // Simulate process death: a new client cannot submit the old token.
  const restarted = new SessionClient(async () => assert.fail("old token replay"), () => {}, Date.now, store);
  assert.equal(await restarted.restore(), false);
  response.resolve(tokens(2));
  assert.deepEqual(await Promise.all([a, b]), [true, true]);
  assert.equal(await store.read(), "RT2");
});

test("revoked stored token is rejected on boot and removed", async () => {
  const store = createMemoryStore();
  await store.write("RT1");
  const notices = [];
  const client = new SessionClient(async () => { throw unauthorized(); }, notice => notices.push(notice), Date.now, store);
  await assert.rejects(client.restore(), SessionEndedError);
  assert.equal(await store.read(), null);
  assert.equal(client.capture(), null);
  assert.equal(notices.length, 1);
});

test("known offline before dispatch retains stored RT and allows manual retry", async () => {
  const store = createMemoryStore();
  await store.write("RT1");
  let offline = true, calls = 0;
  const client = new SessionClient(async () => { calls++; return tokens(2); }, () => assert.fail("unexpected logout"), Date.now, store, async () => offline);
  await assert.rejects(client.restore(), OfflineError);
  assert.equal(calls, 0);
  assert.equal(client.capture(), null);
  assert.equal(await store.read(), "RT1");
  offline = false;
  assert.equal(await client.restore(), true);
  assert.equal(await store.read(), "RT2");
});

test("explicit pre-rotation 429 restores original RT and allows a later attempt", async () => {
  const store = createMemoryStore();
  await store.write("RT1");
  let calls = 0;
  const client = new SessionClient(async () => {
    if (++calls === 1) throw new ApiError(429, "Rate limited");
    return tokens(2);
  }, () => assert.fail("unexpected logout"), Date.now, store);
  await assert.rejects(client.restore(), error => error.status === 429);
  assert.equal(await store.read(), "RT1");
  assert.equal(await client.restore(), true);
  assert.equal(await store.read(), "RT2");
});

for (const [name, error] of [
  ["timeout", new Error("timeout")],
  ["ambiguous 500", new ApiError(500, "server error")],
]) {
  test(name + " after dispatch clears saved RT and does not replay", async () => {
    const store = createMemoryStore();
    await store.write("RT1");
    let calls = 0;
    const client = new SessionClient(async () => { calls++; throw error; }, () => {}, Date.now, store);
    await assert.rejects(client.restore(), SessionEndedError);
    assert.equal(await store.read(), null);
    assert.equal(await client.restore(), false);
    assert.equal(calls, 1);
  });
}

test("logout waits for an in-flight RT write and removes it before remote revocation", async () => {
  const store = createMemoryStore(), writing = deferred(), release = deferred();
  const originalWrite = store.write;
  store.write = async value => {
    if (value === "RT2") { writing.resolve(); await release.promise; }
    await originalWrite(value);
  };
  let revoked = false;
  const client = new SessionClient(async (path, method, body, token) => {
    if (path === "/auth/refresh") return tokens(2);
    if (path === "/auth/logout") {
      assert.equal(token, "AT2");
      assert.equal(await store.read(), null);
      revoked = true;
      return;
    }
    throw unauthorized();
  }, () => {}, Date.now, store);
  await client.start(tokens(1));
  const request = client.request("/subscriptions");
  const rejected = assert.rejects(request, SessionEndedError);
  await writing.promise;
  const logout = client.logout();
  release.resolve();
  await Promise.all([logout, rejected]);
  assert.equal(revoked, true);
  assert.equal(await store.read(), null);
  assert.equal(client.capture(), null);
});

test("logout during remote rotation never writes late RT2", async () => {
  const store = createMemoryStore(), response = deferred(), sent = deferred();
  const writes = [];
  const originalWrite = store.write;
  store.write = async value => { writes.push(value); await originalWrite(value); };
  const client = new SessionClient(async (path, method, body, token) => {
    if (path === "/auth/refresh") { sent.resolve(); return response.promise; }
    if (path === "/auth/logout-all") { assert.equal(token, "AT2"); return; }
    throw unauthorized();
  }, () => {}, Date.now, store);
  await client.start(tokens(1));
  const rejected = assert.rejects(client.request("/subscriptions"), SessionEndedError);
  await sent.promise;
  const logout = client.logout(true);
  response.resolve(tokens(2));
  await Promise.all([logout, rejected]);
  assert.deepEqual(writes, ["RT1"]);
  assert.equal(await store.read(), null);
});

test("late refresh from old session cannot overwrite a later login's persisted token", async () => {
  const store = createMemoryStore(), sent = deferred(), response = deferred();
  const client = new SessionClient(async (path, method, body, token) => {
    if (path === "/auth/refresh") { sent.resolve(); return response.promise; }
    if (token === "AT1") throw unauthorized();
    return token;
  }, () => {}, Date.now, store);
  await client.start(tokens(1));
  const rejected = assert.rejects(client.request("/subscriptions"), SessionEndedError);
  await sent.promise;
  await client.clear();
  await client.start(tokens(3));
  response.resolve(tokens(2));
  await rejected;
  assert.equal(await store.read(), "RT3");
  assert.equal(await client.request("/subscriptions"), "AT3");
});

test("storage erase failure stops rotation before dispatch and blocks stale restore", async () => {
  const store = createMemoryStore();
  await store.write("RT1");
  const originalRemove = store.remove;
  let fail = true, calls = 0;
  store.remove = async () => {
    if (fail) throw Error("locked");
    await originalRemove();
  };
  const notices = [];
  const client = new SessionClient(async () => { calls++; return tokens(2); }, (_, failed) => notices.push(failed), Date.now, store);
  await assert.rejects(client.restore(), SessionStorageError);
  assert.deepEqual(notices, [true]);
  assert.equal(calls, 0);
  assert.equal(await store.read(), "RT1");
  fail = false;
  assert.equal(await client.restore(), false);
  assert.equal(await store.read(), null);
  assert.equal(calls, 0);
});

test("failed RT2 write fails closed and never exposes the new AT", async () => {
  const store = createMemoryStore();
  await store.write("RT1");
  store.write = async () => { throw Error("storage full"); };
  const client = new SessionClient(async () => tokens(2), () => {}, Date.now, store);
  await assert.rejects(client.restore(), SessionEndedError);
  assert.equal(await store.read(), null);
  assert.equal(client.capture(), null);
});

test("remote logout failure still removes persisted token", async () => {
  const store = createMemoryStore();
  const client = new SessionClient(async () => { throw Error("network"); }, () => {}, Date.now, store);
  await client.start(tokens(1));
  await assert.rejects(client.logout(), /network/);
  assert.equal(await store.read(), null);
  assert.equal(client.capture(), null);
});

test("remote session management sends the current AT and preserves local RT on 404", async () => {
  const store = createMemoryStore(), calls = [];
  const client = new SessionClient(async (path, method, body, token) => {
    calls.push({ path, method, token });
    if (path === "/auth/sessions") return [{ id: "other", isCurrent: false }];
    if (path.endsWith("/foreign")) throw new ApiError(404, "Not Found");
  }, () => assert.fail("current session must remain active"), Date.now, store);
  await client.start(tokens(1));
  const scope = client.capture();
  assert.deepEqual(await client.request("/auth/sessions"), [{ id: "other", isCurrent: false }]);
  await client.request("/auth/sessions/other", "DELETE");
  await assert.rejects(client.request("/auth/sessions/foreign", "DELETE"), e => e.status === 404);
  assert.equal(calls.length, 3);
  assert.ok(calls.every(call => call.token === "AT1"));
  assert.equal(client.capture(), scope);
  assert.equal(await store.read(), "RT1");
});
