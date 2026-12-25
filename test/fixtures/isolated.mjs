import net from 'node:net';

/** Runs something with every network connection refused, for this process and the git commands it starts (Q2). */
export async function withoutNetwork(run) {
  const { connect } = net.Socket.prototype, protocol = process.env.GIT_ALLOW_PROTOCOL;
  const refuse = () => { throw new Error('this test must not use the network'); };
  net.Socket.prototype.connect = refuse;
  process.env.GIT_ALLOW_PROTOCOL = 'none';
  try { return await run(); } finally {
    net.Socket.prototype.connect = connect;
    if (protocol === undefined) delete process.env.GIT_ALLOW_PROTOCOL; else process.env.GIT_ALLOW_PROTOCOL = protocol;
  }
}
