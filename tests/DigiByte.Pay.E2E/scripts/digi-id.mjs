// Digi-ID signing with keys made only for the end-to-end run (specs/048). They protect nothing and hold nothing: each is the hash of
// the name below, so every process of a run gets the same one. Never use them for a wallet.
import { createECDH, createHash, randomBytes } from 'node:crypto';

const N = 0xfffffffffffffffffffffffffffffffebaaedce6af48a03bbfd25e8cd0364141n;
const sha256 = (data) => createHash('sha256').update(data).digest();
const toBig = (bytes) => BigInt(`0x${Buffer.from(bytes).toString('hex')}`);
const toBytes = (number) => Buffer.from(number.toString(16).padStart(64, '0'), 'hex');

function publicPoint(secret) {
    const curve = createECDH('secp256k1');
    curve.setPrivateKey(secret);
    return curve.getPublicKey(null, 'compressed');
}

function inverse(value) {
    let [a, b, x, y] = [((value % N) + N) % N, N, 1n, 0n];
    while (b) {
        const q = a / b;
        [a, b, x, y] = [b, a - q * b, y, x - q * y];
    }
    return ((x % N) + N) % N;
}

function base58check(payload) {
    const bytes = Buffer.concat([payload, sha256(sha256(payload)).subarray(0, 4)]);
    const alphabet = '123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz';
    let text = '';
    for (let n = toBig(bytes); n > 0n; n /= 58n) text = alphabet[Number(n % 58n)] + text;
    return text;
}

export function testIdentity(name) {
    const secret = sha256(`digipay-e2e ${name}`);
    const hash = createHash('ripemd160').update(sha256(publicPoint(secret))).digest();
    return { secret, address: base58check(Buffer.concat([Buffer.from([30]), hash])) };
}

/** The base64 compact signature a DigiByte wallet gives for a text shorter than 253 bytes. */
export function signMessage({ secret }, text) {
    const magic = Buffer.from('DigiByte Signed Message:\n');
    const message = Buffer.from(text);
    const digest = toBig(sha256(sha256(Buffer.concat([Buffer.from([magic.length]), magic, Buffer.from([message.length]), message]))));
    const k = randomBytes(32);
    const point = publicPoint(k);
    const r = toBig(point.subarray(1)) % N;
    let s = (inverse(toBig(k)) * (digest + r * toBig(secret))) % N;
    let recovery = point[0] - 2;
    if (s > N / 2n) [s, recovery] = [N - s, recovery ^ 1];
    return Buffer.concat([Buffer.from([31 + recovery]), toBytes(r), toBytes(s)]).toString('base64');
}

export const operator = testIdentity('operator');
export const merchant = testIdentity('merchant');
