// A stand-in for the Finnhub and Polygon APIs (docs/configuration.md, "Market data"), for end-to-end tests only:
// never shipped, no dependencies, no real data. Prices are made up from the symbol, so a scenario knows what the
// Markets lens must show. Each provider checks for its key header, as the real ones do.
//
//   GET /finnhub/quote?symbol=ABBV                                  a quote: price 100 + (symbol code sum % 200),
//                                                                    change +1.25, as of now
//   GET /finnhub/stock/candle?...                                   {"s":"no_data"} (Polygon serves the closes)
//   GET /polygon/v2/aggs/ticker/ABBV/range/1/day/{fromMs}/{toMs}    weekday closes from fromMs to yesterday, rising
//                                                                    by 0.5 a day to the quote's previous close
//
// Test controls:
//   GET /_calls                                                     every provider call so far (method, path, key)
//
// Environment: PORT (8080).
// @ts-check
import http from 'node:http';

const port = Number(process.env.PORT ?? 8080);
/** @type {{ provider: string, path: string, key: string | null }[]} */
const calls = [];
const DAY_MS = 86_400_000;

/** @param {http.ServerResponse} res @param {number} status @param {unknown} body */
const json = (res, status, body) => {
  res.writeHead(status, { 'Content-Type': 'application/json' });
  res.end(JSON.stringify(body));
};

/** The made-up price of a symbol: 100 plus its character codes' sum modulo 200. */
const priceOf = (/** @type {string} */ symbol) =>
  100 + ([...symbol].reduce((sum, c) => sum + c.charCodeAt(0), 0) % 200);

http
  .createServer((req, res) => {
    const url = new URL(req.url ?? '/', 'http://stub');
    if (url.pathname === '/_calls') return json(res, 200, calls);

    if (url.pathname.startsWith('/finnhub/')) {
      const key = req.headers['x-finnhub-token'];
      calls.push({ provider: 'finnhub', path: url.pathname + url.search, key: typeof key === 'string' ? key : null });
      if (!key) return json(res, 401, { error: 'Please use an API key.' });
      if (url.pathname === '/finnhub/quote') {
        const price = priceOf(url.searchParams.get('symbol') ?? '');
        return json(res, 200, {
          c: price,
          d: 1.25,
          dp: Number(((1.25 / (price - 1.25)) * 100).toFixed(4)),
          h: price + 1,
          l: price - 2,
          o: price - 1,
          pc: price - 1.25,
          t: Math.floor(Date.now() / 1000),
        });
      }
      if (url.pathname === '/finnhub/stock/candle') return json(res, 200, { s: 'no_data' });
      return json(res, 404, { error: 'Not found' });
    }

    const aggs = url.pathname.match(/^\/polygon\/v2\/aggs\/ticker\/([^/]+)\/range\/1\/day\/(\d+)\/(\d+)$/);
    if (aggs) {
      const auth = req.headers.authorization ?? null;
      calls.push({ provider: 'polygon', path: url.pathname + url.search, key: auth });
      if (!auth?.startsWith('Bearer ')) return json(res, 401, { status: 'ERROR', error: 'API key required' });
      const symbol = decodeURIComponent(aggs[1]);
      const from = Number(aggs[2]);
      const yesterday = Math.floor(Date.now() / DAY_MS) * DAY_MS - DAY_MS;
      /** @type {number[]} */
      const days = [];
      for (let day = Math.ceil(from / DAY_MS) * DAY_MS; day <= yesterday; day += DAY_MS) {
        const weekday = new Date(day).getUTCDay();
        if (weekday !== 0 && weekday !== 6) days.push(day);
      }
      const last = priceOf(symbol) - 1.25;
      const results = days.map((day, i) => {
        const close = Number((last - (days.length - 1 - i) * 0.5).toFixed(2));
        // Polygon's daily bars start at midnight in New York.
        return { o: close, h: close, l: close, c: close, v: 1000, t: day + 5 * 3_600_000 };
      });
      return json(res, 200, { ticker: symbol, status: 'OK', resultsCount: results.length, results });
    }

    json(res, 404, { error: 'Not found' });
  })
  .listen(port, () => console.log(`stub markets on :${port}`));
