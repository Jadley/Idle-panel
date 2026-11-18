const { spawn } = require('node:child_process');
const { once } = require('node:events');

class Chrome {
  constructor(executable, profile, url, bounds) {
    this.child = spawn(executable, [
      '--user-data-dir=' + profile,
      '--no-first-run',
      '--no-default-browser-check',
      '--remote-debugging-pipe',
      '--new-window',
      '--window-position=' + bounds.left + ',' + bounds.top,
      '--window-size=' + bounds.width + ',' + bounds.height,
      url,
    ], { stdio: ['ignore', 'ignore', 'ignore', 'pipe', 'pipe'] });

    this.pending = new Map();
    this.nextId = 1;
    this.buffer = '';
    this.input = this.child.stdio[3];
    this.output = this.child.stdio[4];

    const end = () => {
      this.ended = true;
      for (const finish of this.pending.values()) finish(new Error('O Chrome foi fechado.'));
      this.pending.clear();
    };
    this.child.on('error', end);
    this.child.on('exit', end);
    this.input?.on('error', end);
    this.output?.on('error', end);
    this.output?.setEncoding('utf8');
    this.output?.on('data', text => this.receive(text));
    this.output?.on('end', end);
  }

  receive(text) {
    this.buffer += text;
    let delimiter;
    while ((delimiter = this.buffer.indexOf('\0')) !== -1) {
      const raw = this.buffer.slice(0, delimiter);
      this.buffer = this.buffer.slice(delimiter + 1);
      const message = JSON.parse(raw);
      const finish = this.pending.get(message.id);
      if (finish) {
        finish(message.error ? new Error(message.error.message) : null, message.result);
      }
    }
  }

  send(method, params = {}, sessionId) {
    if (this.ended || !this.input?.writable) return Promise.reject(new Error('O Chrome foi fechado.'));
    const id = this.nextId++;
    return new Promise((resolve, reject) => {
      const finish = (error, result) => {
        clearTimeout(timeout);
        this.pending.delete(id);
        if (error) reject(error);
        else resolve(result);
      };
      const timeout = setTimeout(() => finish(new Error('O Chrome não respondeu.')), 4_000);
      this.pending.set(id, finish);
      this.input.write(JSON.stringify({ id, method, params, sessionId }) + '\0', error => {
        if (error) finish(error);
      });
    });
  }

  async close() {
    if (this.child.exitCode !== null || this.child.signalCode !== null || !this.child.pid) return;
    const exited = once(this.child, 'exit').catch(() => {});
    await this.send('Browser.close').catch(() => {});
    const fallback = setTimeout(() => this.child.kill(), 1_500);
    try { await exited; }
    finally { clearTimeout(fallback); }
  }
}

module.exports = { Chrome };
