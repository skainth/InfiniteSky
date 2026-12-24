/* InfiniteSky prototypes — shared mock data + fake services.
 * Pure browser JS, no dependencies. Exposes window.Mock.
 * All songs, artists and lyrics are fictional (invented for the prototypes).
 */
(function () {
  'use strict';

  const wait = (ms) => new Promise((r) => setTimeout(r, ms));
  const clone = (o) => JSON.parse(JSON.stringify(o));

  // ---------------------------------------------------------------- formatting
  function fmtTime(sec) {
    sec = Math.max(0, Math.round(sec || 0));
    return String(Math.floor(sec / 60)).padStart(2, '0') + ':' + String(sec % 60).padStart(2, '0');
  }
  function fmtLrcTime(sec) {
    sec = Math.max(0, sec);
    const m = Math.floor(sec / 60);
    const s = sec - m * 60;
    return String(m).padStart(2, '0') + ':' + s.toFixed(2).padStart(5, '0');
  }
  function fmtKB(kb) { return kb >= 1024 ? (kb / 1024).toFixed(1) + ' MB' : Math.round(kb) + ' KB'; }

  // ---------------------------------------------------------------- multi-value
  const PROTECTED = ['AC/DC'];
  function splitMulti(s) {
    if (!s) return [];
    let tmp = s;
    PROTECTED.forEach((n, i) => { tmp = tmp.split(n).join('\u0000' + i + '\u0000'); });
    return tmp.split(/\s*[\/;,]\s*/)
      .map((x) => x.replace(/\u0000(\d+)\u0000/g, (m, i) => PROTECTED[+i]).trim())
      .filter(Boolean);
  }
  function sanitize(s) {
    return (s || '').replace(/[\\/:*?"<>|]/g, '_').replace(/[. ]+$/, '').trim();
  }
  /** "<Title> - <Artist 1, Artist 2>.<ext>" */
  function buildFilename(tags, ext) {
    const t = sanitize(tags.title);
    const a = sanitize(splitMulti(tags.artists).join(', '));
    if (!t || !a) return null; // caller should warn: missing Title/Artists
    return t + ' - ' + a + '.' + ext;
  }
  /** "Will save as: [Queen] • [David Bowie]" */
  function parsedPreview(artists) {
    const parts = splitMulti(artists);
    return parts.length ? parts.map((p) => '[' + p + ']').join(' • ') : '—';
  }

  // ---------------------------------------------------------------- lyrics utils
  /** Parse LRC or plain text. Folds an [offset:] header into timestamps (LRC +N = earlier). */
  function parseLRC(text) {
    const lines = [];
    let offsetMs = 0;
    let synced = false;
    (text || '').split(/\r?\n/).forEach((raw) => {
      const off = raw.match(/^\[offset:\s*([+-]?\d+)\]/i);
      if (off) { offsetMs = parseInt(off[1], 10); return; }
      if (/^\[(ar|ti|al|by|length|re|ve):/i.test(raw)) return;
      const stamps = [...raw.matchAll(/\[(\d{1,2}):(\d{2}(?:\.\d{1,3})?)\]/g)];
      const body = raw.replace(/\[\d{1,2}:\d{2}(?:\.\d{1,3})?\]/g, '').trim();
      if (stamps.length) {
        synced = true;
        stamps.forEach((m) => lines.push({ t: parseInt(m[1], 10) * 60 + parseFloat(m[2]), text: body }));
      } else if (raw.trim()) {
        lines.push({ t: null, text: raw.trim() });
      }
    });
    if (synced) {
      lines.forEach((l) => { if (l.t != null) l.t = Math.max(0, l.t - offsetMs / 1000); });
      lines.sort((a, b) => (a.t ?? 0) - (b.t ?? 0));
    }
    return { lines, synced, foldedOffsetMs: -offsetMs };
  }
  function toLRC(lines) {
    return lines.map((l) => (l.t != null ? '[' + fmtLrcTime(l.t) + '] ' : '') + l.text).join('\n');
  }
  /** App convention: +ms = lyrics appear LATER. Negative results clamp to 0. */
  function applyOffset(lines, ms) {
    return lines.map((l) => ({ t: l.t == null ? null : Math.max(0, l.t + ms / 1000), text: l.text }));
  }
  function stripTimestamps(text) { return parseLRC(text).lines.map((l) => l.text).join('\n'); }
  function normalizeLRC(text) { return toLRC(parseLRC(text).lines); }
  function activeIndex(lines, t) {
    let idx = -1;
    for (let i = 0; i < lines.length; i++) { if (lines[i].t != null && lines[i].t <= t) idx = i; else if (lines[i].t != null) break; }
    return idx;
  }
  /** ≤2 s green, 2–5 s amber, >5 s red ("timing likely wrong") */
  function durationBand(diffSec) {
    const d = Math.abs(diffSec);
    return d <= 2 ? 'green' : d <= 5 ? 'amber' : 'red';
  }
  /** Synced first, then band/diff, partial always last within group. */
  function rankLyrics(cands, localDuration) {
    const score = (c) => (c.partial ? 1e6 : 0) + Math.abs(c.duration - localDuration);
    const synced = cands.filter((c) => c.type === 'synced').sort((a, b) => score(a) - score(b));
    const plain = cands.filter((c) => c.type !== 'synced').sort((a, b) => score(a) - score(b));
    return synced.concat(plain);
  }

  // ---------------------------------------------------------------- album art (SVG)
  function artURI(spec, size) {
    size = size || 300;
    const { h1 = 260, h2 = 200, motif = 'sun', label = '', variant = 0 } = spec || {};
    const s = 300;
    const shapes = {
      sun: `<circle cx="150" cy="${170 + variant * 10}" r="${70 - variant * 8}" fill="hsl(${h2} 95% 65%)" opacity=".9"/>
            ${[0, 1, 2, 3, 4].map((i) => `<rect x="0" y="${190 + i * 16}" width="300" height="${5 + i}" fill="hsl(${h1} 60% 12%)" opacity=".55"/>`).join('')}`,
      circles: [0, 1, 2, 3].map((i) => `<circle cx="${110 + variant * 30}" cy="${140}" r="${110 - i * 26}" fill="none" stroke="hsl(${h2} 90% ${70 - i * 8}%)" stroke-width="${6 + i * 2}" opacity=".8"/>`).join(''),
      grid: [...Array(8)].map((_, i) => `<line x1="${i * 40 + variant * 6}" y1="0" x2="${i * 40 - 60}" y2="300" stroke="hsl(${h2} 90% 70%)" stroke-width="2" opacity=".45"/>`).join('') +
            `<rect x="70" y="70" width="160" height="160" fill="none" stroke="hsl(${h2} 95% 75%)" stroke-width="6"/>`,
      waves: [...Array(6)].map((_, i) => `<path d="M0 ${120 + i * 26} Q75 ${90 + i * 26 + variant * 8} 150 ${120 + i * 26} T300 ${120 + i * 26}" fill="none" stroke="hsl(${h2} 90% ${75 - i * 6}%)" stroke-width="5" opacity=".75"/>`).join(''),
      stripes: [...Array(7)].map((_, i) => `<rect x="${i * 50 - 40 + variant * 10}" y="-40" width="22" height="400" transform="rotate(25 150 150)" fill="hsl(${h2} 95% 55%)" opacity="${0.25 + i * 0.08}"/>`).join('') +
            `<polygon points="150,60 240,230 60,230" fill="none" stroke="hsl(${h2} 100% 70%)" stroke-width="8"/>`,
    };
    const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${s} ${s}" width="${size}" height="${size}">
      <defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1">
        <stop offset="0" stop-color="hsl(${h1} 70% ${variant === 2 ? 22 : 32}%)"/><stop offset="1" stop-color="hsl(${(h1 + 40) % 360} 75% 10%)"/></linearGradient></defs>
      <rect width="300" height="300" fill="url(#g)"/>${shapes[motif] || shapes.sun}
      ${label ? `<text x="18" y="282" font-family="Segoe UI,Roboto,sans-serif" font-size="17" font-weight="700" fill="white" opacity=".9" letter-spacing="1">${label.toUpperCase().replace(/&/g, '&amp;')}</text>` : ''}
    </svg>`;
    return 'data:image/svg+xml;utf8,' + encodeURIComponent(svg);
  }
  /** Gradient ♪ fallback thumbnail */
  function fallbackArtURI(seed) {
    const h = (seed * 47) % 360;
    const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100"><defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="hsl(${h} 30% 55%)"/><stop offset="1" stop-color="hsl(${h + 40} 30% 35%)"/></linearGradient></defs><rect width="100" height="100" fill="url(#g)"/><text x="50" y="66" text-anchor="middle" font-size="46" fill="white" opacity=".85">♪</text></svg>`;
    return 'data:image/svg+xml;utf8,' + encodeURIComponent(svg);
  }

  // ---------------------------------------------------------------- lyric pools (original lines)
  const POOL = [
    'Streetlights hum a song we used to know', 'Counting every window on the overpass',
    'I left my shadow waiting at the station', 'Your voice is static on a midnight radio',
    'We were paper boats on a neon river', 'Hold the moment till it learns our names',
    'Every orbit brings me back to you', 'The city breathes in silver and in blue',
    "Don't let the morning find us sleeping", 'I keep a map of places we have never been',
    'Turn it up until the ceiling disappears', 'Spinning slow above the fairground lights',
    'All the clocks forgot to tell the time', 'We could run until the skyline bends',
    'Catch me falling through the afterglow', 'Say it once, say it like you mean it',
    'Little sparks in a cardboard sky', 'I hear the ocean in a telephone',
    'Leave the porch light on for me tonight', 'We are louder than the thunder now',
    'Golden dust on the dashboard', 'Fold the evening into your pocket',
    'Nothing here but echoes and the rain', 'Wake me when the world is gold again',
  ];
  const POOL_PA = [
    'Saanjh dhali te dil vich chaanan', 'Kacchi sadak te teri yaad turdi',
    'Hawa ne gall kitti pippal naal', 'Taare ginde raat langh gayi',
    'Mitti di khushboo, baarish di aas', 'Chann vi ruk ke sunda gaana',
    'Door kite vajdi algoze di taan', 'Akhan vich supne, hathan vich chaa',
  ];
  function makeLines(seed, duration, pool) {
    pool = pool || POOL;
    const n = 18;
    const start = 12 + (seed % 5);
    const step = (duration - start - 25) / n;
    const out = [];
    for (let i = 0; i < n; i++) {
      const chorus = i >= 8 && i < 12; // repeat a chorus block
      const text = chorus ? pool[(seed + i - 8) % pool.length] : pool[(seed * 3 + i) % pool.length];
      out.push({ t: +(start + i * step + (i % 3) * 0.37).toFixed(2), text });
    }
    return out;
  }

  // ---------------------------------------------------------------- library
  const EMPTY = { title: '', artists: '', album: '', albumArtist: '', year: '', track: '', genre: '', lyricist: '', composer: '', comments: '' };
  const FIELDS = [
    { key: 'title', label: 'Title', group: 'essential' },
    { key: 'artists', label: 'Artists', group: 'essential', multi: true },
    { key: 'album', label: 'Album', group: 'essential' },
    { key: 'year', label: 'Year', group: 'essential' },
    { key: 'genre', label: 'Genre', group: 'essential', multi: true },
    { key: 'albumArtist', label: 'Album Artist', group: 'credits', multi: true },
    { key: 'track', label: 'Track', group: 'credits' },
    { key: 'lyricist', label: 'Lyricist', group: 'credits' },
    { key: 'composer', label: 'Composer', group: 'credits' },
    { key: 'comments', label: 'Comments', group: 'credits' },
  ];

  const RAW = [
    {
      id: 't1', fileName: 'track_07.mp3', folder: 'Inbox', ext: 'mp3', sizeMB: 9.4, duration: 248,
      bitrate: '320 kbps CBR', sampleRate: '44.1 kHz', bitDepth: '—', channels: 'Stereo', codec: 'LAME 3.100', tagStd: 'ID3v2.3',
      dateAdded: '2026-12-14 09:12', modified: '2026-12-14 09:10',
      tags: { ...EMPTY }, art: null, lyrics: null,
      truth: { title: 'Midnight Ferris Wheel', artists: 'Neon Harbor', album: 'Afterglow Arcade', albumArtist: 'Neon Harbor', year: '2021', track: '3/11', genre: 'Synthwave/Electronic', lyricist: 'Tess Arden', composer: 'Tess Arden; Milo Grant', comments: '' },
      look: { h1: 285, h2: 330, motif: 'sun' },
    },
    {
      id: 't2', fileName: 'Golden Hour (Remastered 2019) - Lumen Vale.flac', folder: 'Inbox', ext: 'flac', sizeMB: 34.2, duration: 271,
      bitrate: '984 kbps', sampleRate: '96 kHz', bitDepth: '24-bit', channels: 'Stereo', codec: 'FLAC 1.4.3', tagStd: 'Vorbis Comments',
      dateAdded: '2026-12-13 22:40', modified: '2026-12-13 22:38',
      tags: { ...EMPTY, title: 'Golden Hour (Remastered 2019)', artists: 'Lumen Vale' },
      art: { w: 300, h: 300, kb: 38, fmt: 'JPG', source: 'Embedded', variant: 2 }, lyrics: null,
      truth: { title: 'Golden Hour', artists: 'Lumen Vale', album: 'Slow Light', albumArtist: 'Lumen Vale', year: '2017', track: '5/10', genre: 'Indie Pop', lyricist: 'Ines Vale', composer: 'Ines Vale; Rafe Collins', comments: '' },
      look: { h1: 30, h2: 48, motif: 'circles' },
    },
    {
      id: 't3', fileName: 'Paper Satellites - The Quiet Static, Ana Ríos.mp3', folder: 'Music/Indie', ext: 'mp3', sizeMB: 8.1, duration: 213,
      bitrate: '320 kbps CBR', sampleRate: '44.1 kHz', bitDepth: '—', channels: 'Stereo', codec: 'LAME 3.100', tagStd: 'ID3v2.4',
      dateAdded: '2026-12-10 18:05', modified: '2026-12-11 08:00',
      tags: { title: 'Paper Satellites', artists: 'The Quiet Static / Ana Ríos', album: 'Low Orbit', albumArtist: 'The Quiet Static', year: '2022', track: '2/9', genre: 'Indie Rock', lyricist: '', composer: '', comments: 'ripped 2023' },
      art: { w: 1000, h: 1000, kb: 212, fmt: 'JPG', source: 'Embedded', variant: 0 }, lyrics: 'plain',
      truth: { title: 'Paper Satellites', artists: 'The Quiet Static / Ana Ríos', album: 'Low Orbit', albumArtist: 'The Quiet Static', year: '2022', track: '2/9', genre: 'Indie Rock', lyricist: 'Ana Ríos', composer: 'Theo Marsh', comments: 'ripped 2023' },
      look: { h1: 210, h2: 185, motif: 'grid' },
    },
    {
      id: 't4', fileName: 'Saanjh - Mira Kaur.flac', folder: 'Music/Punjabi', ext: 'flac', sizeMB: 41.8, duration: 312,
      bitrate: '1,072 kbps', sampleRate: '48 kHz', bitDepth: '24-bit', channels: 'Stereo', codec: 'FLAC 1.4.2', tagStd: 'Vorbis Comments',
      dateAdded: '2026-12-08 11:30', modified: '2026-12-08 11:30',
      tags: { title: 'Saanjh', artists: 'Mira Kaur', album: 'Saanjh', albumArtist: 'Mira Kaur', year: '2023', track: '1/1', genre: 'Punjabi Folk', lyricist: '', composer: '', comments: '' },
      art: { w: 1400, h: 1400, kb: 690, fmt: 'JPG', source: 'Embedded', variant: 0 }, lyrics: 'synced', lyricsOffsetHeader: 300, lang: 'pan',
      truth: { title: 'Saanjh', artists: 'Mira Kaur', album: 'Saanjh', albumArtist: 'Mira Kaur', year: '2023', track: '1/1', genre: 'Punjabi Folk', lyricist: 'Harjot Sandhu', composer: 'Gurmeet Bawa Jr.', comments: '' },
      look: { h1: 15, h2: 340, motif: 'waves' },
    },
    {
      id: 't5', fileName: '01 Unknown.mp3', folder: 'Downloads', ext: 'mp3', sizeMB: 5.6, duration: 236,
      bitrate: '192 kbps CBR', sampleRate: '44.1 kHz', bitDepth: '—', channels: 'Stereo', codec: 'LAME 3.99', tagStd: 'ID3v2.3',
      dateAdded: '2026-12-12 20:14', modified: '2026-12-12 20:14',
      tags: { ...EMPTY }, art: null, lyrics: null,
      truth: { title: 'Velvet Thunder', artists: 'Ironclad Sun', album: 'Rust & Rapture', albumArtist: 'Ironclad Sun', year: '2019', track: '4/12', genre: 'Hard Rock', lyricist: 'Cole Brennan', composer: 'Ironclad Sun', comments: '' },
      look: { h1: 0, h2: 22, motif: 'stripes' },
    },
    {
      id: 't6', fileName: 'Rainroom - Oslo Lanterns.flac', folder: 'Music/Chill', ext: 'flac', sizeMB: 27.5, duration: 254,
      bitrate: '868 kbps', sampleRate: '44.1 kHz', bitDepth: '16-bit', channels: 'Stereo', codec: 'FLAC 1.4.3', tagStd: 'Vorbis Comments',
      dateAdded: '2026-12-01 09:00', modified: '2026-12-02 10:12',
      tags: { title: 'Rainroom', artists: 'Oslo Lanterns', album: 'Window Weather', albumArtist: 'Oslo Lanterns', year: '2020', track: '7/10', genre: 'Chillout', lyricist: 'Sigrid Holm', composer: 'Sigrid Holm', comments: '' },
      art: { w: 1200, h: 1200, kb: 455, fmt: 'JPG', source: 'Embedded', variant: 0 }, lyrics: 'synced',
      truth: { title: 'Rainroom', artists: 'Oslo Lanterns', album: 'Window Weather', albumArtist: 'Oslo Lanterns', year: '2020', track: '7/10', genre: 'Chillout', lyricist: 'Sigrid Holm', composer: 'Sigrid Holm', comments: '' },
      look: { h1: 200, h2: 230, motif: 'waves' },
    },
    {
      id: 't7', fileName: 'copper_skyline_dax_mercer_ft_juno.mp3', folder: 'Inbox', ext: 'mp3', sizeMB: 7.2, duration: 198, fpMiss: true,
      bitrate: '256 kbps VBR', sampleRate: '44.1 kHz', bitDepth: '—', channels: 'Stereo', codec: 'LAME 3.100', tagStd: 'ID3v2.3',
      dateAdded: '2026-12-14 08:55', modified: '2026-12-14 08:55',
      tags: { ...EMPTY, title: 'Copper Skyline', artists: 'Dax Mercer feat. Juno' }, art: null, lyrics: null,
      truth: { title: 'Copper Skyline', artists: 'Dax Mercer / Juno', album: 'City of Wires', albumArtist: 'Dax Mercer', year: '2024', track: '6/13', genre: 'Hip-Hop', lyricist: 'Dax Mercer; Juno Adeyemi', composer: 'Kilo Beats', comments: '' },
      look: { h1: 25, h2: 195, motif: 'grid' },
    },
    {
      id: 't8', fileName: 'Under Glass - Halcyon Drift.mp3', folder: 'Music/Electronic', ext: 'mp3', sizeMB: 11.3, duration: 297,
      bitrate: '320 kbps CBR', sampleRate: '48 kHz', bitDepth: '—', channels: 'Stereo', codec: 'LAME 3.100', tagStd: 'ID3v2.4',
      dateAdded: '2026-11-28 14:22', modified: '2026-11-28 14:22',
      tags: { title: 'Under Glass', artists: 'Halcyon Drift', album: 'Terrarium', albumArtist: 'Halcyon Drift', year: '2018', track: '1/8', genre: 'Ambient/Electronic', lyricist: '', composer: 'Halcyon Drift', comments: '' },
      art: { w: 800, h: 800, kb: 160, fmt: 'PNG', source: 'Embedded', variant: 1 }, lyrics: null,
      truth: { title: 'Under Glass', artists: 'Halcyon Drift', album: 'Terrarium', albumArtist: 'Halcyon Drift', year: '2018', track: '1/8', genre: 'Ambient/Electronic', lyricist: 'Noor Haddad', composer: 'Halcyon Drift', comments: '' },
      look: { h1: 160, h2: 265, motif: 'circles' },
    },
  ];

  RAW.forEach((t, i) => {
    t.seed = i + 1;
    t.origTags = clone(t.tags);
    t.lang = t.lang || 'eng';
    // embedded lyrics text
    if (t.lyrics === 'synced') {
      const lines = makeLines(t.seed, t.duration, t.id === 't4' ? POOL_PA : POOL);
      t.lyricsText = (t.lyricsOffsetHeader ? '[offset:+' + t.lyricsOffsetHeader + ']\n' : '') + toLRC(lines);
    } else if (t.lyrics === 'plain') {
      t.lyricsText = makeLines(t.seed, t.duration).map((l) => l.text).join('\n');
    } else t.lyricsText = '';
  });

  const library = RAW;

  function needsTags(t) { return !t.tags.title || !t.tags.artists || !t.tags.album; }
  /** completeness pills: [{label, kind:'ok'|'warn'|'info'}] */
  function pills(t) {
    const p = [];
    if (t.art) p.push({ label: 'Art ✓', kind: 'ok' });
    if (t.lyrics === 'synced') p.push({ label: 'Synced ♪', kind: 'ok' });
    else if (t.lyrics === 'plain') p.push({ label: 'Lyrics', kind: 'info' });
    if (needsTags(t)) p.push({ label: 'Needs Tags', kind: 'warn' });
    return p;
  }
  function displayTitle(t) { return t.tags.title || t.fileName.replace(/\.(mp3|flac)$/i, ''); }
  function displayArtists(t) { return splitMulti(t.tags.artists).join(', ') || 'Unknown artist'; }
  function thumbURI(t, size) {
    if (!t.art) return fallbackArtURI(t.seed);
    return artURI({ ...t.look, variant: t.art.variant || 0, label: t.art.w >= 600 ? (t.tags.album || '') : '' }, size || 80);
  }

  const SORTS = {
    'Date Added (newest)': (a, b) => b.dateAdded.localeCompare(a.dateAdded),
    'Date Added (oldest)': (a, b) => a.dateAdded.localeCompare(b.dateAdded),
    'File Name (A–Z)': (a, b) => a.fileName.localeCompare(b.fileName),
    'Title': (a, b) => displayTitle(a).localeCompare(displayTitle(b)),
    'Artist': (a, b) => displayArtists(a).localeCompare(displayArtists(b)),
    'Date Modified': (a, b) => b.modified.localeCompare(a.modified),
  };
  /** filter: {q, format:'All'|'MP3'|'FLAC', lyrics:'All'|'With Lyrics'|'No Lyrics', needsTags:bool, sort} */
  function queryLibrary(f) {
    f = f || {};
    const q = (f.q || '').toLowerCase().trim();
    return library.filter((t) => {
      if (f.format && f.format !== 'All' && t.ext !== f.format.toLowerCase()) return false;
      if (f.lyrics === 'With Lyrics' && !t.lyrics) return false;
      if (f.lyrics === 'No Lyrics' && t.lyrics) return false;
      if (f.needsTags && !needsTags(t)) return false;
      if (!q) return true;
      return [t.fileName, t.tags.title, t.tags.artists, t.tags.album].some((s) => (s || '').toLowerCase().includes(q));
    }).sort(SORTS[f.sort] || SORTS['Date Added (newest)']);
  }
  const byId = (id) => library.find((t) => t.id === id);

  // ---------------------------------------------------------------- paths, destinations, rules
  const ROOT = { desktop: 'D:\\Music Library\\', android: '/storage/emulated/0/' };
  const destinations = [
    { id: 'inplace', label: 'In-place', path: null },
    { id: 'rock', label: 'Rock Classics', path: { desktop: 'D:\\Music Library\\Rock Classics', android: '/storage/emulated/0/Music/Rock Classics' } },
    { id: 'indie', label: 'Indie Picks', path: { desktop: 'D:\\Music Library\\Indie Picks', android: '/storage/emulated/0/Music/Indie Picks' } },
    { id: 'desi', label: 'Desi', path: { desktop: 'D:\\Music Library\\Desi', android: '/storage/emulated/0/Music/Desi' } },
    { id: 'electronic', label: 'Electronic', path: { desktop: 'D:\\Music Library\\Electronic', android: '/storage/emulated/0/Music/Electronic' } },
    { id: 'chill', label: 'Chill', path: { desktop: 'D:\\Music Library\\Chill', android: '/storage/emulated/0/Music/Chill' } },
  ];
  const rules = [
    { field: 'genre', contains: 'rock', dest: 'rock' },
    { field: 'genre', contains: 'indie', dest: 'indie' },
    { field: 'genre', contains: 'punjabi', dest: 'desi' },
    { field: 'genre', contains: 'electronic', dest: 'electronic' },
    { field: 'genre', contains: 'chill', dest: 'chill' },
  ];
  /** Smart Folder Rules (case-insensitive contains) -> matching destinations */
  function matchRules(tags) {
    const ids = [...new Set(rules.filter((r) => (tags[r.field] || '').toLowerCase().includes(r.contains)).map((r) => r.dest))];
    return ids.map((id) => destinations.find((d) => d.id === id));
  }
  function folderPath(t, platform) {
    return platform === 'android' ? ROOT.android + t.folder : ROOT.desktop + t.folder.replace(/\//g, '\\');
  }
  function fullPath(t, platform) {
    return folderPath(t, platform) + (platform === 'android' ? '/' : '\\') + t.fileName;
  }
  /** Target path for save: dest id ('inplace' or destination id) + new filename */
  function targetPath(t, tags, destId, platform) {
    const name = buildFilename(tags, t.ext) || t.fileName;
    const d = destinations.find((x) => x.id === destId);
    const folder = !d || d.id === 'inplace' ? folderPath(t, platform) : d.path[platform];
    return folder + (platform === 'android' ? '/' : '\\') + name;
  }

  // ---------------------------------------------------------------- auto-suggest
  const artistIndex = [...new Set(RAW.flatMap((t) => splitMulti(t.truth.artists).concat(splitMulti(t.truth.albumArtist)))
    .concat(['Queen', 'David Bowie', 'AC/DC', 'Daft Punk', 'Diljit Dosanjh', 'Dua Lipa', 'Dave Brubeck', 'Juno Adeyemi', 'Neon Hearts', 'Various Artists']))].sort();
  const genreIndex = [...new Set(RAW.flatMap((t) => splitMulti(t.truth.genre))
    .concat(['Rock', 'Pop', 'Synthpop', 'Bhangra', 'Lo-Fi', 'Jazz', 'Classic Rock', 'Soundtrack', 'R&B', 'House']))].sort();
  /** Segment matching: suggests for the active token after last , / ; */
  function suggest(text, kind) {
    const idx = kind === 'genre' ? genreIndex : artistIndex;
    const m = (text || '').match(/^(.*[\/;,]\s*)?([^\/;,]*)$/);
    const head = m && m[1] ? m[1] : '';
    const token = (m ? m[2] : text || '').trim();
    if (token.length < 1) return { token, items: [], complete: () => text };
    const items = idx.filter((x) => x.toLowerCase().startsWith(token.toLowerCase()) && x.toLowerCase() !== token.toLowerCase())
      .concat(idx.filter((x) => !x.toLowerCase().startsWith(token.toLowerCase()) && x.toLowerCase().includes(token.toLowerCase())))
      .slice(0, 6);
    return { token, items, complete: (item) => head + item };
  }

  // ---------------------------------------------------------------- online lookups (fake)
  function matchesFor(t) {
    const tr = t.truth;
    return [
      { id: t.id + '-m1', tags: clone(tr), confidence: 96, duration: t.duration + 1, source: 'AcoustID → MusicBrainz', releaseType: 'Album', mbid: 'b1f2…' + t.seed + 'a9' },
      { id: t.id + '-m2', tags: { ...clone(tr), title: tr.title + ' (Live at Paradiso)', album: tr.album + ' (Live)', year: String(+tr.year + 2), track: '9/14' }, confidence: 74, duration: t.duration + 124, source: 'MusicBrainz', releaseType: 'Live' },
      { id: t.id + '-m3', tags: { ...clone(tr), album: 'Night Drive Essentials ' + (+tr.year + 1), albumArtist: 'Various Artists', year: String(+tr.year + 1), track: '14/40' }, confidence: 68, duration: t.duration - 1, source: 'MusicBrainz', releaseType: 'Compilation' },
    ];
  }

  /**
   * Identify pipeline (FR-2): fingerprint (first 120 s) -> fallback tags/filename -> candidates.
   * opts: { onStage(stageText, pct), acoustIdKey: true }
   * resolves { method: 'fingerprint'|'tags'|'none', matches: [...] }
   */
  async function identify(t, opts) {
    opts = opts || {};
    const stage = opts.onStage || (() => {});
    const key = opts.acoustIdKey !== false;
    if (key) {
      stage('Decoding first 120 s of audio…', 10); await wait(650);
      stage('Generating Chromaprint fingerprint…', 35); await wait(500);
      stage('Querying AcoustID…', 55); await wait(600);
      if (!t.fpMiss) {
        stage('Loading MusicBrainz releases…', 85); await wait(450);
        stage('Done', 100);
        return { method: 'fingerprint', matches: matchesFor(t) };
      }
      stage('No fingerprint match — trying existing tags / filename…', 65); await wait(700);
    } else {
      stage('Fingerprinting is off — add an AcoustID key in Sources & API Keys.', 30); await wait(900);
      stage('Searching by existing tags / filename…', 60); await wait(700);
    }
    stage('Loading MusicBrainz releases…', 85); await wait(450);
    stage('Done', 100);
    return { method: 'tags', matches: matchesFor(t).map((m, i) => ({ ...m, confidence: [88, 62, 57][i], source: 'Tag search → MusicBrainz' })) };
  }

  /** Manual search (FR-2.3) over Title/Artist/Album */
  async function manualSearch(q) {
    await wait(700);
    const norm = (s) => (s || '').toLowerCase();
    const hits = [];
    RAW.forEach((t) => {
      const tr = t.truth;
      const ok = (!q.title || norm(tr.title).includes(norm(q.title))) &&
                 (!q.artist || norm(tr.artists).includes(norm(q.artist))) &&
                 (!q.album || norm(tr.album).includes(norm(q.album)));
      if (ok && (q.title || q.artist || q.album)) hits.push(...matchesFor(t).map((m, i) => ({ ...m, confidence: [91, 70, 64][i], source: 'Manual search → MusicBrainz', forTrack: t.id })));
    });
    return hits;
  }

  /** Album art candidates (FR-4). Streams results via onResult(art) in "parallel". */
  function artCandidates(t, tags) {
    const L = (tags && tags.album) || t.truth.album;
    return [
      { id: 'a1', source: 'Cover Art Archive', w: 1200, h: 1200, kb: 482, fmt: 'JPG', uri: artURI({ ...t.look, label: L, variant: 0 }, 600) },
      { id: 'a2', source: 'iTunes', w: 3000, h: 3000, kb: 2950, fmt: 'JPG', uri: artURI({ ...t.look, label: L, variant: 0 }, 600), resize: { w: 1200, h: 1200, kb: 486 } },
      { id: 'a3', source: 'Deezer', w: 1000, h: 1000, kb: 214, fmt: 'JPG', uri: artURI({ ...t.look, label: L, variant: 1 }, 600) },
      { id: 'a4', source: 'Discogs', w: 1400, h: 1388, kb: 655, fmt: 'JPG', uri: artURI({ ...t.look, label: '', variant: 2 }, 600) },
      { id: 'a5', source: 'Last.fm', w: 600, h: 600, kb: 88, fmt: 'PNG', uri: artURI({ h1: (t.look.h1 + 180) % 360, h2: t.look.h2, motif: t.look.motif, label: L, variant: 1 }, 600) },
    ];
  }
  async function findArt(t, tags, opts) {
    opts = opts || {};
    const all = artCandidates(t, tags);
    const delays = [450, 600, 750, 1000, 1250];
    const out = [];
    await Promise.all(all.map((a, i) => wait(delays[i]).then(() => { out.push(a); opts.onResult && opts.onResult(a, out.slice()); })));
    return out;
  }
  /** Simulated clipboard / URL / local image */
  function pastedArt(t, kind) {
    const map = {
      url: { id: 'p-url', source: 'Pasted URL', w: 1600, h: 1600, kb: 1240, fmt: 'JPG' },
      image: { id: 'p-img', source: 'Clipboard image', w: 2400, h: 2400, kb: 3600, fmt: 'PNG', resize: { w: 1200, h: 1200, kb: 512 } },
      local: { id: 'p-local', source: 'Local file', w: 900, h: 900, kb: 260, fmt: 'JPG' },
    };
    const a = map[kind];
    return { ...a, uri: artURI({ h1: (t.look.h1 + 90) % 360, h2: (t.look.h2 + 60) % 360, motif: ['circles', 'stripes', 'waves'][Object.keys(map).indexOf(kind)], label: t.truth.album, variant: 1 }, 600) };
  }

  /** Lyrics candidates (FR-3.1) */
  function lyricsCandidates(t) {
    const pool = t.id === 't4' ? POOL_PA : POOL;
    const base = makeLines(t.seed, t.duration, pool);
    const shift = (lines, s) => lines.map((l) => ({ t: +(l.t + s).toFixed(2), text: l.text }));
    const c = [
      { id: 'l1', type: 'synced', source: 'LRCLIB', duration: t.duration + 0.4, alsoFound: ['NetEase'], text: toLRC(base), lang: t.lang },
      { id: 'l2', type: 'synced', source: 'Musixmatch', duration: t.duration + 3.2, text: toLRC(shift(base, 0.6)), lang: t.lang,
        credits: { lyricist: t.truth.lyricist, composer: t.truth.composer } },
      { id: 'l3', type: 'synced', source: 'Megalobiz', duration: t.duration + 11.0, text: '[offset:+500]\n' + toLRC(shift(base, 2.4)), lang: t.lang },
      { id: 'l4', type: 'plain', source: 'LRCLIB', duration: t.duration + 0.4, text: base.map((l) => l.text).join('\n'), lang: t.lang },
      { id: 'l5', type: 'plain', source: 'Musixmatch', duration: t.duration + 3.2, partial: true,
        text: base.slice(0, 6).map((l) => l.text).join('\n') + '\n…\n(Partial lyrics — full text requires a paid plan)', lang: t.lang },
    ];
    return rankLyrics(c, t.duration);
  }
  /** opts: {onResult(c, allSoFar), refresh:bool}. Uses 7-day cache unless refresh. Query normalization shown via onStage. */
  const lyricsCache = {};
  async function searchLyrics(t, tags, opts) {
    opts = opts || {};
    const key = t.id + '|' + (tags.title || '') + '|' + (tags.artists || '');
    if (lyricsCache[key] && !opts.refresh) {
      await wait(150);
      opts.onStage && opts.onStage('Loaded from cache (7 days) — Refresh to re-query');
      lyricsCache[key].forEach((c, i, arr) => opts.onResult && opts.onResult(c, arr.slice(0, i + 1)));
      return lyricsCache[key];
    }
    const titleN = (tags.title || '').replace(/\s*\((feat\.|live|radio edit)[^)]*\)|\s*-\s*Remastered \d{4}|\s*\(Remastered \d{4}\)/gi, '').trim();
    opts.onStage && opts.onStage('Searching LRCLIB (get + search in parallel), Musixmatch, Megalobiz…');
    if (titleN !== (tags.title || '').trim()) { await wait(400); opts.onStage && opts.onStage('Retrying with normalized title “' + titleN + '”…'); }
    const all = lyricsCandidates(t);
    const out = [];
    const delays = [500, 700, 850, 1000, 1150];
    await Promise.all(all.map((c, i) => wait(delays[i]).then(() => { out.push(c); opts.onResult && opts.onResult(c, rankLyrics(out.slice(), t.duration)); })));
    lyricsCache[key] = rankLyrics(out, t.duration);
    opts.onStage && opts.onStage(out.length + ' results');
    return lyricsCache[key];
  }

  // ---------------------------------------------------------------- fake audio player
  function createPlayer() {
    let t = 0, playing = false, timer = null, duration = 1;
    const subs = new Set();
    const emit = () => subs.forEach((f) => f(p));
    const p = {
      get t() { return t; }, get playing() { return playing; }, get duration() { return duration; },
      load(d) { p.pause(); duration = d || 1; t = 0; emit(); },
      play() {
        if (playing) return; playing = true; let last = performance.now();
        timer = setInterval(() => { const now = performance.now(); t += (now - last) / 1000; last = now; if (t >= duration) { t = duration; p.pause(); } emit(); }, 100);
        emit();
      },
      pause() { playing = false; clearInterval(timer); emit(); },
      toggle() { playing ? p.pause() : p.play(); },
      seek(x) { t = Math.max(0, Math.min(duration, x)); emit(); },
      skip(d) { p.seek(t + d); },
      on(fn) { subs.add(fn); return () => subs.delete(fn); },
    };
    return p;
  }

  // ---------------------------------------------------------------- save (mutates library)
  /**
   * changes: { tags, art (candidate|null|'keep'|'remove'), lyricsText (string|undefined), lyricsType, destId }
   * returns { track, renamed, moved, path }
   */
  async function saveTrack(t, changes, platform) {
    await wait(600); // 4-step safe write (copy -> write+verify -> move+verify -> delete original)
    const newName = buildFilename(changes.tags, t.ext) || t.fileName;
    const d = destinations.find((x) => x.id === changes.destId);
    const moved = d && d.id !== 'inplace';
    const renamed = newName !== t.fileName;
    t.tags = clone(changes.tags);
    t.origTags = clone(changes.tags);
    t.fileName = newName;
    if (moved) t.folder = d.path.android.replace(ROOT.android, '');
    if (changes.art === 'remove') t.art = null;
    else if (changes.art && changes.art !== 'keep') {
      const a = changes.art.resize ? { ...changes.art, ...changes.art.resize } : changes.art;
      t.art = { w: a.w, h: a.h, kb: a.kb, fmt: a.fmt, source: a.source, variant: changes.art.id === 'a3' ? 1 : changes.art.id === 'a4' ? 2 : 0 };
    }
    if (typeof changes.lyricsText === 'string') {
      t.lyricsText = changes.lyricsText;
      t.lyrics = !changes.lyricsText.trim() ? null : parseLRC(changes.lyricsText).synced ? 'synced' : 'plain';
    }
    t.modified = '2026-12-14 11:40';
    t.tagStd = t.ext === 'mp3' ? 'ID3v2.4' : 'Vorbis Comments';
    return { track: t, renamed, moved, path: fullPath(t, platform || 'desktop') };
  }

  /** field-level diff vs original embedded tags */
  function changedFields(orig, cur) { return FIELDS.filter((f) => (orig[f.key] || '') !== (cur[f.key] || '')).map((f) => f.key); }

  const providers = [
    { name: 'AcoustID', cat: 'Fingerprinting', tier: 'Free key', status: 'Connected ✓', enabled: true },
    { name: 'MusicBrainz', cat: 'Metadata', tier: 'Free, no key', status: 'No key needed', enabled: true },
    { name: 'LRCLIB', cat: 'Lyrics', tier: 'Free, no key', status: 'No key needed', enabled: true },
    { name: 'Musixmatch', cat: 'Lyrics', tier: 'Free + paid tiers', status: 'Key saved – unverified', enabled: true },
    { name: 'Cover Art Archive', cat: 'Album Art', tier: 'Free, no key', status: 'No key needed', enabled: true },
    { name: 'iTunes Search API', cat: 'Album Art', tier: 'Free, no key', status: 'No key needed', enabled: true },
    { name: 'Deezer API', cat: 'Album Art', tier: 'Free, no key', status: 'No key needed', enabled: true },
    { name: 'Discogs', cat: 'Metadata', tier: 'Free key', status: 'Connected ✓', enabled: true },
    { name: 'Last.fm', cat: 'Album Art', tier: 'Free key', status: 'Key required – not set', enabled: false },
  ];

  window.Mock = {
    // data
    library, FIELDS, EMPTY, SORTS, destinations, rules, providers, artistIndex, genreIndex,
    // queries
    queryLibrary, byId, pills, needsTags, displayTitle, displayArtists, thumbURI, artURI, fallbackArtURI,
    // paths & rules
    folderPath, fullPath, targetPath, matchRules,
    // text helpers
    fmtTime, fmtLrcTime, fmtKB, splitMulti, sanitize, buildFilename, parsedPreview, changedFields,
    // lyrics helpers
    parseLRC, toLRC, applyOffset, stripTimestamps, normalizeLRC, activeIndex, durationBand, rankLyrics,
    // services
    identify, manualSearch, matchesFor, findArt, artCandidates, pastedArt, searchLyrics, lyricsCandidates, suggest, saveTrack,
    createPlayer, wait, clone,
  };
})();
