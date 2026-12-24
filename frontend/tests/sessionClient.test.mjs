import { test } from "node:test";
import assert from "node:assert/strict";
import { SessionClient, ApiError, SessionEndedError } from "../src/services/sessionClient.ts";

const tokens = (n) => ({ accessToken: "AT"+n, refreshToken: "RT"+n, expiresIn: 900 });
const deferred = () => { let resolve, reject; const promise = new Promise((a,b)=>{resolve=a; reject=b;}); return {promise,resolve,reject}; };
const unauthorized = () => new ApiError(401,"Unauthorized");

test("five concurrent 401 responses share one refresh and retry once", async () => {
  let refreshes = 0, initial = 0;
  const gate = deferred();
  const client = new SessionClient(async (path, method, body, token) => {
    if (path === "/auth/refresh") { refreshes++; assert.equal(body.refreshToken,"RT1"); return gate.promise; }
    if (token === "AT1") { initial++; throw unauthorized(); }
    assert.equal(token,"AT2"); return "ok";
  }, () => assert.fail("unexpected logout"));
  await client.start(tokens(1));
  const calls = Array.from({length:5}, () => client.request("/subscriptions"));
  await new Promise(setImmediate);
  assert.equal(initial,5);
  assert.equal(refreshes,1);
  gate.resolve(tokens(2));
  assert.deepEqual(await Promise.all(calls),Array(5).fill("ok"));
});

test("late 401 uses already rotated access token without a second refresh", async () => {
  const late = deferred();
  let refreshes = 0;
  const client = new SessionClient(async (path, method, body, token) => {
    if (path === "/auth/refresh") { refreshes++; return tokens(2); }
    if (token === "AT1") { if(path === "/late") return late.promise; throw unauthorized(); }
    return token;
  }, () => assert.fail("unexpected logout"));
  await client.start(tokens(1));
  const old = client.request("/late");
  assert.equal(await client.request("/fast"), "AT2");
  late.reject(unauthorized());
  assert.equal(await old,"AT2");
  assert.equal(refreshes,1);
});

test("uncertain refresh failure clears only the affected session and never retries", async () => {
  let refreshes=0, ended=0;
  const client = new SessionClient(async (path) => {
    if(path === "/auth/refresh") { refreshes++; throw new Error("network"); }
    throw unauthorized();
  }, () => ended++);
  await client.start(tokens(1));
  await assert.rejects(client.request("/subscriptions"), /yeniden giriş/);
  assert.equal(refreshes,1);
  assert.equal(ended,1);
  assert.equal(client.capture(),null);
});

test("late refresh cannot mutate or clear a newer login", async () => {
  const gate=deferred();
  let ended=0;
  const client = new SessionClient(async (path, method, body, token) => {
    if(path === "/auth/refresh") return gate.promise;
    if(token==="AT1") throw unauthorized();
    return token;
  },()=>ended++);
  await client.start(tokens(1));
  const old=client.request("/subscriptions");
  await new Promise(setImmediate);
  await client.start(tokens(3));
  gate.resolve(tokens(2));
  await assert.rejects(old,/Oturum değişti/);
  assert.equal(await client.request("/subscriptions"),"AT3");
  assert.equal(ended,0);
});

test("logout waits for an existing refresh, revokes remotely, and clears locally", async () => {
  const gate=deferred(); let logoutToken; let ended=0;
  const client = new SessionClient(async (path, method, body, token) => {
    if(path === "/auth/refresh") return gate.promise;
    if(path === "/auth/logout") { logoutToken=token; return; }
    throw unauthorized();
  },()=>ended++);
  await client.start(tokens(1));
  const pending=client.request("/subscriptions");
  const rejected=assert.rejects(pending,/Oturum değişti/);
  await new Promise(setImmediate);
  const logout=client.logout();
  gate.resolve(tokens(2));
  await logout; await rejected;
  assert.equal(logoutToken,"AT2");
  assert.equal(ended,1);
  assert.equal(client.capture(),null);
});

test("429 from refresh is not retried automatically and does not destroy the session", async () => {
  let calls=0; const client=new SessionClient(async (path)=>{
    if(path==="/auth/refresh"){calls++;throw new ApiError(429,"Rate limited");}
    throw unauthorized();
  },()=>assert.fail("unexpected logout"));
  await client.start(tokens(1)); const scope=client.capture();
  await assert.rejects(client.request("/subscriptions"), e=>e.status===429);
  assert.equal(calls,1); assert.equal(client.capture(),scope);
});

test("network errors on a mutation are not retried", async () => {
  let calls=0; const client=new SessionClient(async()=>{calls++;throw new Error("network");},()=>assert.fail("unexpected logout"));
  await client.start(tokens(1));
  await assert.rejects(client.request("/subscriptions","POST",{}),/network/);
  assert.equal(calls,1);
});

test("failed remote logout clears locally but reports the failure", async () => {
  let ended=0; const client=new SessionClient(async()=>{throw new Error("network");},()=>ended++);
  await client.start(tokens(1));
  await assert.rejects(client.logout(),/network/);
  assert.equal(ended,1); assert.equal(client.capture(),null);
});

test("remote logout-all rejects a protected mutation and ends the session once", async () => {
  const calls = [], notices = [];
  const client = new SessionClient(async (path, method) => {
    calls.push([path, method]);
    throw unauthorized();
  }, notice => notices.push(notice));
  await client.start(tokens(1));
  await assert.rejects(client.request("/subscriptions", "POST", {}), SessionEndedError);
  assert.deepEqual(calls, [["/subscriptions", "POST"], ["/auth/refresh", "POST"]]);
  assert.equal(client.capture(), null);
  assert.equal(notices.length, 1);
  assert.match(notices[0], /yeniden giriş/);
});

test("a second 401 after a successful refresh closes the session without retrying again", async () => {
  const calls = [], notices = [];
  const client = new SessionClient(async (path, method, body, token) => {
    calls.push([path, token]);
    if (path === "/auth/refresh") return tokens(2);
    throw unauthorized();
  }, notice => notices.push(notice));
  await client.start(tokens(1));
  await assert.rejects(client.request("/subscriptions", "POST", {}), SessionEndedError);
  assert.deepEqual(calls, [["/subscriptions", "AT1"], ["/auth/refresh", undefined], ["/subscriptions", "AT2"]]);
  assert.equal(client.capture(), null);
  assert.equal(notices.length, 1);
});

test("403 is an authorization error and does not end a valid session", async () => {
  let calls = 0;
  const client = new SessionClient(async () => {
    calls++;
    throw new ApiError(403, "Forbidden");
  }, () => assert.fail("unexpected logout"));
  await client.start(tokens(1));
  const scope = client.capture();
  await assert.rejects(client.request("/subscriptions"), e => e.status === 403);
  assert.equal(calls, 1);
  assert.equal(client.capture(), scope);
});

