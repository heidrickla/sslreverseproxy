import { pbkdf2Sync, randomBytes } from 'node:crypto';
import { DatabaseSync } from 'node:sqlite';
import { e2eDatabase } from '../playwright.config';
import { adminKey } from './session';

const rounds = 1_000;

/**
 * Claims the run's admin key, then stores its hash again with 1,000 rounds in place of the service's 120,000.
 * The service checks a key on every request, with the rounds stored beside it, and that was 40% of the run's
 * CPU. The keys that apikeys.spec.ts and setup.spec.ts make keep the full count.
 */
export default async () => {
  const [, prefix, secret] = (await adminKey()).split('.');
  const salt = randomBytes(16);
  const db = new DatabaseSync(e2eDatabase);
  try {
    db.exec('PRAGMA busy_timeout = 5000');
    // A Development control plane has no pepper, so the hash is of the secret alone.
    const { changes } = db.prepare('UPDATE ApiKeys SET SecretHash = ?, Salt = ?, Iterations = ? WHERE Prefix = ?')
      .run(pbkdf2Sync(secret, salt, rounds, 32, 'sha256'), salt, rounds, prefix);
    if (Number(changes) !== 1) throw new Error('The admin key is not in the run\'s database.');
  } finally {
    db.close();
  }
};
