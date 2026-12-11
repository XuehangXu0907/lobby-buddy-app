// Writes the interop test vectors the app's tests check its port of the Lobby Buddy
// plugin against. Every expected value comes from the plugin's own modules, which
// this script only imports: it writes nothing but the output file.
// No clock, time zone or Math.random: random numbers come from fixed lists, and the
// synthetic rating games from a seeded generator.
//
// Usage, from the app repo root:
//   node tools/interop/make-vectors.mjs ../room-shuffle tests/fixtures/interop/lobby-buddy-vectors.json

import { mkdirSync, writeFileSync } from 'node:fs'
import { dirname, isAbsolute, join, relative, resolve, sep } from 'node:path'
import { pathToFileURL } from 'node:url'

const [pluginArg, outArg] = process.argv.slice(2)
if (!pluginArg || !outArg) {
  console.error('usage: node tools/interop/make-vectors.mjs <plugin dir> <output json>')
  process.exit(2)
}
const pluginDir = resolve(pluginArg)
const outPath = resolve(outArg)
const fromPlugin = relative(pluginDir, outPath)
if (fromPlugin !== '..' && !fromPlugin.startsWith(`..${sep}`) && !isAbsolute(fromPlugin)) {
  console.error('refusing to write into the plugin folder')
  process.exit(2)
}

const load = name => import(pathToFileURL(join(pluginDir, `${name}.js`)).href)
const {
  VERSION, formatChatMessages, signTeamLines, readRoster, localPuuidOf, comparePlacement, pendingMoves, wrongTeamPlayers, splitNames, displayName
} = await load('index')
const { blueCountOptions, combinations } = await load('balance')
const { RECENT_CUSTOM_GAMES, pairKey, pairWeights, repeatCost, withSentSplits, variedSplit } = await load('variety')
const { MAYHEM_MODE, MATCHED_TYPE, RATING_GAMES, HALF_LIFE_GAMES, MIN_GAMES, NEUTRAL, gameScore, playerRating } = await load('rating')
const { sha256Hex, newNonce, signLine, verifyLine } = await load('post-code')
const { parseTeamLine, teamPostOf, planFrom, newestIgnoredLine, latestAssignment, nextMove, shouldAttempt } = await load('autoswitch')
const { postStart, lockRemaining, createShuffleLock } = await load('shuffle-lock')
const { LANGUAGES, setLanguage, t } = await load('i18n')
const { sgpBaseFrom, fromClientGame } = await load('history')

const seq = v => {
  let i = 0
  return () => v[i++]
}

// seq(v) that also tells how many numbers were drawn.
const counted = v => {
  let i = 0
  const next = () => v[i++]
  next.draws = () => i
  return next
}

// --- postCode -----------------------------------------------------------------

const sha256 = ['abc', '', 'a'.repeat(100), '【一队】1. Ann#NA1', '😀'].map(text => ({ text, hex: sha256Hex(text) }))

const nonce = [
  [0, 0, 0],
  [0.999999, 0.999999, 0.999999],
  [1, 1, 1],
  [0.5, 0.03125, 0.96875],
  [0.0312499, 0.0625, 0.9]
].map(randoms => ({ randoms, nonce: newNonce(seq(randoms)) }))

const base = { text: '【一队】1. Ann 2. Bob#NA1', puuid: 'p1', partyId: 'party-1', nonce: 'ABC', team: 1 }
const sign = [
  base,
  { ...base, team: 2 },
  ...['  x  ', '\uFEFFx\uFEFF', 'x\u0085', '\u00A0x', 'a\nb', 'a\rb', 'a\u2028b', '', ' '].map(text => ({ ...base, text })),
  { ...base, puuid: '' },
  { ...base, partyId: null },
  { ...base, team: 3 },
  ...['ab', 'abc', 'ILO', 'AB\n'].map(n => ({ ...base, nonce: n })),
  { ...base, text: '[1팀] 1. 하늘 2. Bob' },
  { ...base, text: '【一隊】1. 小狐狸 2. 藍天' },
  { ...base, text: '[Team 1] 1. 😀Ann 2. Bob' }
].map(input => ({ ...input, line: signLine(input) }))

const check = (body, fromPuuid = base.puuid, partyId = base.partyId) => ({
  body,
  fromPuuid,
  partyId,
  result: verifyLine({ body, fromPuuid, partyId })
})
const line = sign[0].line
const code = line.slice(line.lastIndexOf('〔') + 1, -1)
const lastCodeChar = line.at(-2)
const verify = [
  ...sign.filter(s => s.line !== null).map(s => check(s.line, s.puuid, s.partyId)),
  check(line.replace('Ann', 'Amn')),
  check(line, 'p2'),
  check(line, base.puuid, 'party-2'),
  check(base.text),
  check(`${line.slice(0, -2)}${lastCodeChar === '0' ? '1' : '0'}〕`),
  check(line.replace(code, code.toLowerCase())),
  check(line.replace('〔', '[').replace('〕', ']')),
  check(line.replace(' 〔', '〔')),
  check(`  ${line}  `),
  check(`${line}\n`),
  check(`${line}\u0085`),
  check(`\uFEFF${line}`),
  check(line.replace(' 〔', '  〔')),
  check(signLine({ ...base, text: '【一队】1. Ann\n2. Bob' })),
  check(null),
  check(line, '')
]

// --- teamLines ----------------------------------------------------------------

const LABELS = [
  '【一队】', '【一隊】', '【二队】', '【二隊】', '【蓝队】', '【红队】', '【藍隊】', '【紅隊】', '【队伍1】', '【隊伍 2】',
  '【一队 均分53】', '【一队平均53】', '[Blue]', '[Red]', '[Team 1]', '[Team 2]', '[1팀]', '[2팀]', '[Team 1 avg 53]'
]
// As the plugin posts them: a space after a [label], none after a 【label】.
const withNames = (label, names) => (label.startsWith('[') ? `${label} ${names}` : `${label}${names}`)
const parse = [
  ...LABELS.flatMap(label => [withNames(label, '1. Player 23 2. Bo b 3. 小狐狸'), withNames(label, 'Ann、Bob#NA1、 Cy ')]),
  '【一队】',
  'hello',
  '【三队】a',
  '[Team 3] a',
  '\uFEFF[Team 1] 1. a',
  '[Team 1] 1. a\u0085',
  '[Team 1] 1. a\r\n',
  '[Team 1] 1. a\rb',
  '[Team 1] 1. a\u2028b',
  '【一队 均分٣】a',
  '[Team 1]1. a 2. b',
  '[Team 1] 1.a',
  '[Team 1] 1. a\u00A02. b',
  '[Team 1] 1. a\u30002. b',
  '[Team 1] 1. a\u00852. b'
].map(body => ({ body, parsed: parseTeamLine(body) }))

const NAMES = { a: 'Ahri Main#NA1', b: '小狐狸Fox#0507', c: 'Yuumi Cat#NA1' }
// Short names that clash only with the others (people outside the split).
const OTHERS_NAMES = { a: 'Me#NA1', b: 'Zed#KR1', c: 'Ahri Main#NA1' }
const formatCases = () => [
  { blue: ['a', 'b'], red: ['c'], names: NAMES, others: null },
  { blue: ['a', 'b'], red: ['c', 'd'], names: { a: 'Same#NA1', b: 'Other#NA1', c: 'Same#EUW', d: t('unknownPlayer') }, others: null },
  { blue: ['a'], red: ['b', 'c'], names: OTHERS_NAMES, others: ['Me#EUW', 'Zed#NA1'] },
  { blue: ['a'], red: ['b', 'c'], names: OTHERS_NAMES, others: null },
  { blue: ['a', 'b', 'c'], red: [], names: NAMES, others: null },
  { blue: [], red: [], names: NAMES, others: null }
]
const format = []
const unknownPlayer = {}
for (const lang of LANGUAGES) {
  setLanguage(lang)
  unknownPlayer[lang] = t('unknownPlayer')
  for (const c of formatCases()) {
    const lines = formatChatMessages({ blue: c.blue, red: c.red }, id => c.names[id], c.others)
    // index.js must share this i18n.js instance, or setLanguage would not reach it.
    if (lines.length && !lines[0].includes(t('chatTeam1'))) throw new Error(`language ${lang} did not reach index.js`)
    format.push({ lang, ...c, lines })
  }
}
setLanguage('en')

const zhLines = ['【一队】1. Ann 2. Bob#NA1', '【二队】1. Cy 2. 小狐狸']
const enLines = ['[Team 1] 1. Ann 2. Bob#NA1', '[Team 2] 1. Cy 2. Dee']
const teamSign = [
  { lines: zhLines, puuid: 'p1', partyId: 'party-1', randoms: [0.5, 0.03125, 0.96875] },
  { lines: enLines, puuid: 'p1', partyId: 'party-1', randoms: [0.1, 0.2, 0.3] },
  { lines: enLines, puuid: 'p1', partyId: '', randoms: [0.1, 0.2, 0.3] },
  { lines: enLines, puuid: null, partyId: 'party-1', randoms: [0.1, 0.2, 0.3] },
  { lines: [enLines[0], 'hello'], puuid: 'p1', partyId: 'party-1', randoms: [0.1, 0.2, 0.3] }
].map(c => ({ ...c, signed: signTeamLines(c.lines, { puuid: c.puuid, partyId: c.partyId, random: seq(c.randoms) }) }))

// --- time ---------------------------------------------------------------------

// Only forms whose value does not depend on the time zone.
const time = [
  '2026-12-10T08:00:00.123Z',
  '2026-12-10T08:00:00.123456Z',
  '2026-12-10T08:00:00Z',
  '2026-12-10T08:00:00.1+02:00',
  '2026-12-10T08:00:00-05:00',
  '2026-12-10',
  'x',
  '',
  '2026-13-01T00:00:00Z',
  '2026-02-30T00:00:00Z',
  '2026-02-32T00:00:00Z',
  '2026-12-10T24:00:00Z',
  '2026-12-10T24:00:00.0001Z',
  '2026-12-10T08:00:00+24:00',
  '2026',
  '2026-12',
  '2026T08:00Z',
  '0000-01-01T00:00:00Z'
].map(text => {
  const ms = Date.parse(text)
  return { text, ms: Number.isNaN(ms) ? null : ms }
})

// --- teamPosts ----------------------------------------------------------------

const BASE_MS = Date.parse('2026-12-10T08:00:00.000Z')
const at = seconds => new Date(BASE_MS + seconds * 1000).toISOString()

// One send as the plugin makes it: team lines in `lang`, signed with one nonce.
const send = (blue, red, { from = 'p1', party = 'party-1', randoms = [0.1, 0.2, 0.3], lang = 'en' } = {}) => {
  setLanguage(lang)
  const lines = formatChatMessages({ blue, red }, name => name, null)
  setLanguage('en')
  return signTeamLines(lines, { puuid: from, partyId: party, random: seq(randoms) })
}

// entries: [{ body, from, at (seconds after the base time, or a text), id? }]
const scenario = (name, partyId, entries) => {
  const messages = entries.map((e, i) => ({
    id: e.id === undefined ? `m${i}` : e.id,
    body: e.body,
    fromPuuid: e.from,
    timestamp: typeof e.at === 'string' || e.at === null ? e.at : at(e.at)
  }))
  const posts = messages.map(m => {
    const post = teamPostOf(m, partyId)
    return post && { team: post.line.team, names: post.line.names, sender: post.sender, nonce: post.nonce }
  })
  const plan = planFrom(messages, partyId)
  const ignored = newestIgnoredLine(messages, partyId)
  const times = [...new Set(messages.map(m => Date.parse(m.timestamp)).filter(Number.isFinite))].sort((a, b) => a - b)
  const sinces = times.length ? [0, times[0], times.at(-1), times.at(-1) + 1] : [0]
  const assignments = []
  for (const labels of [['Ann', 'Ann#NA1'], ['Cy']]) {
    for (const since of [...new Set(sinces)]) {
      const found = latestAssignment(messages, labels, since, partyId)
      assignments.push({ labels, since, result: found && { team: found.team, at: found.at } })
    }
  }
  return { name, partyId, messages, posts, plan, ignoredIndex: ignored ? messages.indexOf(ignored) : null, assignments }
}

const [pairBlue, pairRed] = send(['Ann', 'Bob'], ['Cy', 'Dee'])
const [otherBlue, otherRed] = send(['Eve', 'Fay'], ['Gus', 'Hal'], { from: 'p2', randoms: [0.4, 0.5, 0.6] })
const [sameBlue] = send(['Ann'], [], { randoms: [0.1, 0.2, 0.3] })
const [laterRed] = send([], ['Cy'], { randoms: [0.7, 0.8, 0.9] })
const [clashBlue] = send(['Ann', 'Bob'], [], { from: 'p1', randoms: [0.2, 0.2, 0.2] })
const [clashRed] = send([], ['Cy', 'Dee'], { from: 'p2', randoms: [0.2, 0.2, 0.2] })
const [koPair1] = send(['Ann', 'Bob'], ['Cy'], { lang: 'ko', randoms: [0.3, 0.6, 0.9] })
const [, koPair2] = send(['Ann', 'Bob'], ['Cy'], { lang: 'ko', randoms: [0.3, 0.6, 0.9] })
const [zhBlue, zhRed] = send(['Ann', 'Bob'], ['Cy'], { lang: 'zh-Hans', randoms: [0.3, 0.6, 0.9] })
const [mixBlue] = send(['Ann', 'Bob'], ['Cy'], { lang: 'en', randoms: [0.55, 0.65, 0.75] })
const [, mixRed] = send(['Ann', 'Bob'], ['Cy'], { lang: 'ko', randoms: [0.55, 0.65, 0.75] })
const [hantBlue] = send(['Ann'], ['Cy'], { lang: 'zh-Hant', randoms: [0.15, 0.25, 0.35] })
const [clashA, clashB] = send(['Ann#NA1', 'Ann#KR1'], ['Cy'], { randoms: [0.45, 0.55, 0.65] })
const signAs = (text, team, { from = 'p1', party = 'party-1', nonce = 'ABC' } = {}) => signLine({ text, puuid: from, partyId: party, nonce, team })

const teamScenarios = [
  scenario('same-send pairing', 'party-1', [
    { body: pairBlue, from: 'p1', at: 0 },
    { body: pairRed, from: 'p1', at: 1 }
  ]),
  scenario('a newer send from another player wins', 'party-1', [
    { body: pairBlue, from: 'p1', at: 0 },
    { body: pairRed, from: 'p1', at: 1 },
    { body: otherBlue, from: 'p2', at: 10 },
    { body: otherRed, from: 'p2', at: 11 }
  ]),
  scenario('the newest send can be one line of a pair', 'party-1', [
    { body: pairBlue, from: 'p1', at: 0 },
    { body: pairRed, from: 'p1', at: 1 },
    { body: otherRed, from: 'p2', at: 10 }
  ]),
  scenario('same sender, different nonce: not paired', 'party-1', [
    { body: sameBlue, from: 'p1', at: 0 },
    { body: laterRed, from: 'p1', at: 5 }
  ]),
  scenario('different sender, same nonce: not paired', 'party-1', [
    { body: clashBlue, from: 'p1', at: 0 },
    { body: clashRed, from: 'p2', at: 1 }
  ]),
  scenario('a re-delivered duplicate line does not hide the other side', 'party-1', [
    { body: pairBlue, from: 'p1', at: 0 },
    { body: pairRed, from: 'p1', at: 1 },
    { body: pairRed, from: 'p1', at: 2, id: 'dup' }
  ]),
  scenario('two other-side posts of one send: the newer one is taken', 'party-1', [
    { body: signAs('[Team 2] 1. Cy', 2), from: 'p1', at: 0 },
    { body: signAs('[Team 2] 1. Dee', 2), from: 'p1', at: 1 },
    { body: signAs('[Team 1] 1. Ann', 1), from: 'p1', at: 2 }
  ]),
  scenario('a hand-typed line newest, so it is ignored', 'party-1', [
    { body: pairBlue, from: 'p1', at: 0 },
    { body: pairRed, from: 'p1', at: 1 },
    { body: '[Team 1] 1. Ann 2. Zed', from: 'p3', at: 20 }
  ]),
  scenario('a line signed for another party', 'party-1', [
    { body: send(['Ann'], ['Cy'], { party: 'party-2' })[0], from: 'p1', at: 0 }
  ]),
  scenario('a label that disagrees with the signed team', 'party-1', [
    { body: signAs('[Team 1] 1. Ann', 2), from: 'p1', at: 0 },
    { body: signAs('[Team 2] 1. Cy', 1), from: 'p1', at: 1 }
  ]),
  scenario('an edited name is also the newest ignored line', 'party-1', [
    { body: pairBlue, from: 'p1', at: 0 },
    { body: pairRed.replace('Cy', 'Cx'), from: 'p1', at: 1 }
  ]),
  scenario('an invalid timestamp is skipped', 'party-1', [
    { body: pairBlue, from: 'p1', at: 'x' },
    { body: pairRed, from: 'p1', at: null },
    { body: otherBlue, from: 'p2', at: 3 }
  ]),
  scenario('only invalid timestamps', 'party-1', [{ body: pairBlue, from: 'p1', at: 'x' }, { body: pairRed, from: 'p1', at: '' }]),
  scenario('two posts with equal timestamps: the later message wins', 'party-1', [
    { body: otherBlue, from: 'p2', at: 5 },
    { body: pairBlue, from: 'p1', at: 5 }
  ]),
  scenario('the same two posts in the other order', 'party-1', [
    { body: pairBlue, from: 'p1', at: 5 },
    { body: otherBlue, from: 'p2', at: 5 }
  ]),
  scenario('a pair with equal timestamps', 'party-1', [
    { body: pairRed, from: 'p1', at: 5 },
    { body: pairBlue, from: 'p1', at: 5 }
  ]),
  scenario('messages out of order in the input', 'party-1', [
    { body: otherBlue, from: 'p2', at: 10 },
    { body: pairBlue, from: 'p1', at: 0 },
    { body: pairRed, from: 'p1', at: 1 }
  ]),
  scenario('the old forms', 'party-1', [
    { body: signAs('【一队 均分53】Ann、Bob#NA1', 1), from: 'p1', at: 0 },
    { body: signAs('【二队 均分47】Cy、Dee', 2), from: 'p1', at: 1 }
  ]),
  scenario('the older avg form in English', 'party-1', [
    { body: signAs('[Team 1 avg 53] Ann、Bob', 1), from: 'p1', at: 0 },
    { body: signAs('[Team 2 avg 47] Cy、Dee', 2), from: 'p1', at: 1 }
  ]),
  scenario('one send mixing an en line and a ko line', 'party-1', [
    { body: mixBlue, from: 'p1', at: 0 },
    { body: mixRed, from: 'p1', at: 1 }
  ]),
  scenario('Korean and Chinese sends', 'party-1', [
    { body: koPair1, from: 'p1', at: 0 },
    { body: koPair2, from: 'p1', at: 1 },
    { body: zhBlue, from: 'p2', at: 10 },
    { body: zhRed, from: 'p2', at: 11 },
    { body: hantBlue, from: 'p3', at: 20 }
  ]),
  scenario('an unsigned line older than a valid post: nothing is ignored', 'party-1', [
    { body: '[Team 1] 1. Ann 2. Zed', from: 'p3', at: 0 },
    { body: pairBlue, from: 'p1', at: 5 },
    { body: pairRed, from: 'p1', at: 6 }
  ]),
  scenario('an unsigned line equal in time to a valid post: the later message is newest', 'party-1', [
    { body: pairBlue, from: 'p1', at: 5 },
    { body: '[Team 1] 1. Ann 2. Zed', from: 'p3', at: 5 }
  ]),
  scenario('chatter between posts', 'party-1', [
    { body: 'hello', from: 'p3', at: 0 },
    { body: pairBlue, from: 'p1', at: 1 },
    { body: null, from: 'p3', at: 2 },
    { body: pairRed, from: 'p1', at: 3 },
    { body: 'gg', from: 'p3', at: 4 }
  ]),
  scenario('time zone offsets and fractions', 'party-1', [
    { body: pairBlue, from: 'p1', at: '2026-12-10T10:00:00.5+02:00' },
    { body: pairRed, from: 'p1', at: '2026-12-10T08:00:01.2349Z' }
  ]),
  scenario('numeric and missing ids', 'party-1', [
    { body: pairBlue, from: 'p1', at: 0, id: 17 },
    { body: pairRed, from: 'p1', at: 1, id: null }
  ]),
  scenario('names that clash only by tag', 'party-1', [
    { body: clashA, from: 'p1', at: 0 },
    { body: clashB, from: 'p1', at: 1 }
  ]),
  scenario('a message with no sender', 'party-1', [{ body: pairBlue, from: null, at: 0 }]),
  scenario('no party id', null, [{ body: pairBlue, from: 'p1', at: 0 }]),
  scenario('no messages', 'party-1', []),
  scenario('a player named on both sides over time', 'party-1', [
    { body: send(['Ann'], [], { from: 'p1', randoms: [0.1, 0.1, 0.1] })[0], from: 'p1', at: 0 },
    { body: send([], ['Ann'], { from: 'p2', randoms: [0.2, 0.2, 0.2] })[0], from: 'p2', at: 4 }
  ]),
  scenario('a player named on both sides at the same time', 'party-1', [
    { body: send(['Ann'], [], { from: 'p1', randoms: [0.1, 0.1, 0.1] })[0], from: 'p1', at: 4 },
    { body: send([], ['Ann'], { from: 'p2', randoms: [0.2, 0.2, 0.2] })[0], from: 'p2', at: 4 }
  ]),
  scenario('the same two posts at the same time in the other order', 'party-1', [
    { body: send([], ['Ann'], { from: 'p2', randoms: [0.2, 0.2, 0.2] })[0], from: 'p2', at: 4 },
    { body: send(['Ann'], [], { from: 'p1', randoms: [0.1, 0.1, 0.1] })[0], from: 'p1', at: 4 }
  ]),
  scenario('Ann with the other tag is not me', 'party-1', [
    { body: clashA, from: 'p1', at: 0 },
    { body: signAs('[Team 2] 1. Ann#KR1', 2, { nonce: 'WWW' }), from: 'p1', at: 1 }
  ])
]

const spots = ['blue', 'red', 'spectator']
const moves = []
for (const spot of spots) {
  for (const target of ['blue', 'red']) {
    for (const counts of [
      { blue: 0, red: 0, spectators: 0 },
      { blue: 4, red: 5, spectators: 0 },
      { blue: 5, red: 4, spectators: 1 },
      { blue: 5, red: 5, spectators: 0 },
      { blue: 5, red: 5, spectators: 3 },
      { blue: 5, red: 5, spectators: 4 },
      { blue: 6, red: 7, spectators: 4 }
    ]) {
      for (const spectatorSeats of [0, 4]) {
        moves.push({ spot, target, counts, teamSize: 5, spectatorSeats, move: nextMove({ spot, target, counts, teamSize: 5, spectatorSeats }) })
      }
    }
  }
}
for (const teamSize of [1, 3]) {
  const counts = { blue: teamSize, red: teamSize - 1, spectators: 0 }
  for (const target of ['blue', 'red']) {
    moves.push({ spot: 'spectator', target, counts, teamSize, spectatorSeats: 2, move: nextMove({ spot: 'spectator', target, counts, teamSize, spectatorSeats: 2 }) })
  }
}

const attempts = [[null, 0], [undefined, 5], [1000, 1000], [1000, 2499], [1000, 2500], [1000, 2501], [1000, 900], [0, 1500], [0, 1499]]
  .map(([last, now]) => ({ last: last === undefined ? null : last, now, result: shouldAttempt(last, now) }))

const teamPosts = { scenarios: teamScenarios, nextMove: moves, shouldAttempt: attempts }

// --- shuffleLock --------------------------------------------------------------

const NOW = 1765353600000
const postStartCases = [
  [NOW, NOW - 5000, true],
  [NOW, NOW - 5000, false],
  [NOW, NOW + 5000, false],
  [NOW, NOW, false],
  [NOW, NOW - 60000, false],
  [NOW, null, false],
  [NOW, null, true],
  [NOW, 0, false],
  [NOW, -1, false],
  [0, 0, false],
  [0, 5, false]
].map(([firstSeen, timestamp, live]) => ({
  firstSeen,
  timestamp,
  live,
  result: postStart({ firstSeen, timestamp: timestamp === null ? NaN : timestamp, live })
}))

const remainingCases = [
  [0, 0], [0, NOW], [NOW, NOW], [NOW + 1, NOW], [NOW + 999, NOW], [NOW + 1000, NOW], [NOW + 1001, NOW], [NOW + 1999, NOW],
  [NOW + 2000, NOW], [NOW + 19000, NOW], [NOW + 19001, NOW], [NOW + 19999, NOW], [NOW + 20000, NOW], [NOW - 1, NOW], [NOW - 20000, NOW],
  [20000, 0], [1, 0]
].map(([lockedUntil, now]) => ({ lockedUntil, now, seconds: lockRemaining(lockedUntil, now) }))

const run = ops => {
  let now = NOW
  let changes = 0
  const lock = createShuffleLock({ now: () => now, onChange: () => { changes++ }, setTick: () => 1, clearTick: () => {} })
  const remaining = []
  const locked = []
  const notified = []
  for (const op of ops) {
    now = NOW + op.at
    const before = changes
    if (op.op === 'postedAt') lock.postedAt(NOW + op.start)
    else if (op.op === 'clear') lock.clear()
    remaining.push(lock.remaining())
    locked.push(lock.locked)
    notified.push(changes - before)
  }
  return { ops: ops.map(o => ({ now: NOW + o.at, op: o.op, ...(o.start === undefined ? {} : { start: NOW + o.start }) })), remaining, locked, notified }
}
const sequences = [
  [{ at: 0, op: 'postedAt', start: 0 }, { at: 0, op: 'check' }, { at: 10000, op: 'check' }, { at: 19000, op: 'check' }, { at: 19001, op: 'check' }, { at: 19999, op: 'check' }, { at: 20000, op: 'check' }, { at: 20001, op: 'check' }],
  [{ at: 0, op: 'postedAt', start: -20000 }, { at: 0, op: 'postedAt', start: -20001 }, { at: 0, op: 'postedAt', start: -19999 }, { at: 1, op: 'check' }],
  [{ at: 0, op: 'postedAt', start: -5000 }, { at: 0, op: 'postedAt', start: -10000 }, { at: 100, op: 'check' }, { at: 100, op: 'postedAt', start: -5000 }, { at: 200, op: 'postedAt', start: -2000 }, { at: 300, op: 'check' }],
  [{ at: 0, op: 'postedAt', start: 0 }, { at: 5000, op: 'postedAt', start: 5000 }, { at: 6000, op: 'check' }, { at: 24999, op: 'check' }, { at: 25000, op: 'check' }],
  [{ at: 0, op: 'postedAt', start: 0 }, { at: 3000, op: 'clear' }, { at: 3000, op: 'check' }, { at: 3000, op: 'clear' }, { at: 4000, op: 'postedAt', start: 4000 }, { at: 5000, op: 'check' }],
  [{ at: 0, op: 'clear' }, { at: 1000, op: 'check' }],
  [{ at: 0, op: 'postedAt', start: 0 }, { at: 30000, op: 'check' }, { at: 30000, op: 'clear' }, { at: 30000, op: 'clear' }],
  [{ at: 0, op: 'postedAt', start: 0 }, { at: 25000, op: 'postedAt', start: 0 }, { at: 25000, op: 'postedAt', start: 5000 }, { at: 25000, op: 'check' }, { at: 25001, op: 'postedAt', start: 5001 }, { at: 25002, op: 'check' }]
].map(run)

const shuffleLock = { postStart: postStartCases, remaining: remainingCases, sequences }

// --- teams --------------------------------------------------------------------

const blueCounts = []
for (let humans = 0; humans <= 10; humans++) {
  for (let botsBlue = 0; botsBlue <= 2; botsBlue++) {
    for (let botsRed = 0; botsRed <= 2; botsRed++) {
      for (const teamSize of [5, null]) {
        const options = blueCountOptions(humans, { bots: { blue: botsBlue, red: botsRed }, teamSize })
        blueCounts.push({ humans, botsBlue, botsRed, teamSize, options })
      }
    }
  }
}

const combos = []
for (let size = 0; size <= 6; size++) {
  for (let count = 0; count <= size + 1; count++) combos.push({ size, count, picked: combinations(size, count) })
}

const pairKeys = [['a', 'b'], ['b', 'a'], ['B', 'a'], ['a', 'B'], ['é', 'z'], ['\uFFFD', '😀'], ['😀', '\uFFFD'], ['p10', 'p9'], ['', 'x'], ['same', 'same']]
  .map(([a, b]) => ({ a, b, key: pairKey(a, b) }))

const entriesOf = weights => [...weights.entries()]
const VARIETY_GAMES = [
  { at: 100, teams: [['a', 'b', 'c'], ['d', 'e']] },
  { at: 300, teams: [['a', 'b'], ['c', 'd']] },
  { at: 200, teams: [['a', 'd'], ['b', 'c']] }
]
const pairWeightCases = [
  { games: VARIETY_GAMES, decay: 0.5 },
  { games: VARIETY_GAMES, decay: null },
  { games: [], decay: null },
  { games: null, decay: null },
  // Equal times keep the input order: the first of them is the more recent.
  { games: [{ at: 5, teams: [['a', 'b']] }, { at: 5, teams: [['a', 'c']] }, { at: 9, teams: [['b', 'c']] }], decay: 0.7 },
  // A player listed twice counts once; a team of one has no pair.
  { games: [{ at: 1, teams: [['a', 'a', 'b', 'b'], ['c']] }], decay: 0.7 },
  {
    games: [
      { at: 0, teams: [['a', 'b', 'c'], ['d']] },
      { at: -5, teams: [['a', 'b'], ['c', 'd']] },
      { at: 40, teams: [['a', 'c'], ['b', 'd']] },
      { at: 20, teams: [['a', 'b', 'c', 'd'], []] }
    ],
    decay: 0.7
  }
].map(c => ({ ...c, weights: entriesOf(c.decay === null ? pairWeights(c.games) : pairWeights(c.games, c.decay)) }))

const oneGame = pairWeights([{ at: 1, teams: [['a', 'b'], ['c', 'd']] }])
const twoGames = pairWeights([{ at: 1, teams: [['a', 'b'], ['c', 'd']] }, { at: 0, teams: [['a', 'c'], ['b', 'd']] }])
const repeatCases = [
  [oneGame, ['a', 'b'], ['c', 'd']],
  [oneGame, ['a', 'c'], ['b', 'd']],
  [oneGame, ['a', 'b', 'c'], ['d']],
  [new Map(), ['a', 'b'], ['c', 'd']],
  [twoGames, ['a', 'b'], ['c', 'd']],
  [twoGames, ['c', 'd'], ['a', 'b']],
  [twoGames, ['a', 'b', 'c', 'd'], []],
  [twoGames, [], []],
  // repeatCost does not drop a repeated id: b with a counts twice.
  [twoGames, ['b', 'a', 'a'], ['d']]
].map(([weights, blue, red]) => ({ weights: entriesOf(weights), blue, red, cost: repeatCost(blue, red, weights) }))

const past = (at, tag) => ({ at, teams: [[tag], [`${tag}-red`]] })
const sentCases = [
  { games: [past(10, 'g10'), past(20, 'g20')], sent: [past(15, 's15'), past(30, 's30')], limit: null },
  { games: [past(10, 'g10'), past(20, 'g20')], sent: [], limit: null },
  { games: [], sent: [past(15, 's15'), past(30, 's30')], limit: null },
  { games: [past(10, 'g10'), past(20, 'g20')], sent: [past(15, 's15'), past(30, 's30')], limit: 5 },
  { games: null, sent: null, limit: null },
  // A sent split as old as the newest game is not added; equal times keep the input order.
  { games: [past(20, 'g20a'), past(10, 'g10'), past(20, 'g20b')], sent: [past(20, 's20'), past(25, 's25a'), past(25, 's25b')], limit: 5 },
  { games: [past(0, 'g0')], sent: [past(0, 's0'), past(-1, 's-1')], limit: null },
  { games: [past(10, 'g10'), past(20, 'g20')], sent: [past(30, 's30')], limit: 0 }
].map(c => ({ ...c, result: c.limit === null ? withSentSplits(c.games, c.sent) : withSentSplits(c.games, c.sent, c.limit) }))

const players = n => Array.from({ length: n }, (_, i) => `p${i}`)
const TEN_RATINGS = [30, 75, 52.3, 47.9, 61.15, 38.4, 55.55, 44.2, 69.05, 33.7]
const SIX_GAMES = [
  { at: 100, teams: [['p0', 'p1', 'p2'], ['p3', 'p4', 'p5']] },
  { at: 200, teams: [['p0', 'p3', 'p4'], ['p1', 'p2', 'p5']] }
]
const splitCase = (name, { ids, ratings, games = [], sent = [], r, seats = {}, balance = true, tolerance = 10 }) => {
  const random = counted([r])
  const rating = new Map(ids.map((id, i) => [id, ratings[i]]))
  const split = variedSplit(ids, id => rating.get(id), pairWeights(withSentSplits(games, sent)), random, seats, { balance, tolerance })
  return { name, ids, ratings, games, sent, randoms: [r], draws: random.draws(), seats, balance, tolerance, split }
}
const variedSplits = [
  ...[0, 0.5, 0.999].map(r => splitCase(`10 players rated 30-75, r ${r}`, { ids: players(10), ratings: TEN_RATINGS, r })),
  splitCase('10 players rated 30-75 with a past game and a sent split', {
    ids: players(10),
    ratings: TEN_RATINGS,
    games: [{ at: 100, teams: [['p0', 'p1', 'p2', 'p3', 'p4'], ['p5', 'p6', 'p7', 'p8', 'p9']] }],
    sent: [{ at: 150, teams: [['p0', 'p2', 'p4', 'p6', 'p8'], ['p1', 'p3', 'p5', 'p7', 'p9']] }],
    r: 0.25
  }),
  ...[0, 0.6, 0.999].map(r => splitCase(`6 equal players with 2 past games, r ${r}`, { ids: players(6), ratings: Array(6).fill(50), games: SIX_GAMES, r })),
  splitCase('8 humans and 2 red bots, teamSize 5', {
    ids: players(8),
    ratings: [48, 71.5, 35, 59.25, 50, 42.75, 66, 30.5],
    games: [{ at: 50, teams: [['p0', 'p1', 'p2', 'p3', 'p4'], ['p5', 'p6', 'p7']] }],
    r: 0.3,
    seats: { bots: { blue: 0, red: 2 }, teamSize: 5 }
  }),
  splitCase('5 humans (odd)', { ids: players(5), ratings: [40, 60, 55, 45, 50.5], r: 0.6 }),
  splitCase('balance false with history', {
    ids: players(6),
    ratings: [90, 20, 55, 61, 33, 47],
    games: SIX_GAMES,
    sent: [{ at: 300, teams: [['p0', 'p1', 'p5'], ['p2', 'p3', 'p4']] }],
    r: 0.4,
    balance: false
  }),
  // Uneven past teams and the rating filter leave no split that is least for both games, so
  // the decay (the newer game weighs more) decides which splits are the choice.
  splitCase('the decay decides between balanced splits', {
    ids: players(6),
    ratings: [44, 21, 20, 47, 31, 53],
    games: [{ at: 100, teams: [['p1', 'p4'], ['p0', 'p2', 'p3', 'p5']] }, { at: 200, teams: [['p1', 'p3'], ['p0', 'p2', 'p4', 'p5']] }],
    r: 0
  }),
  splitCase('strong players split up by history', {
    ids: ['a', 'b', 'c', 'd'],
    ratings: [90, 88, 10, 12],
    games: [{ at: 1, teams: [['a', 'c'], ['b', 'd']] }],
    r: 0.3
  }),
  splitCase('no players', { ids: [], ratings: [], r: 0.5 })
]

const teams = {
  recentCustomGames: RECENT_CUSTOM_GAMES,
  blueCountOptions: blueCounts,
  combinations: combos,
  pairKeys,
  pairWeights: pairWeightCases,
  repeatCost: repeatCases,
  withSentSplits: sentCases,
  variedSplit: variedSplits
}

// --- rating -------------------------------------------------------------------

// Synthetic games in the SGP shape gameScore reads, from a seeded LCG. Three rated
// players share 60 games: r0 nearly always counts (more than RATING_GAMES games),
// r1 often, r2 rarely (fewer than MIN_GAMES).
let lcg = 20261210
const rand = () => (lcg = (lcg * 1103515245 + 12345) % 2 ** 31) / 2 ** 31
const below = n => Math.floor(rand() * n)
const chance = p => rand() < p
const RATED = ['r0', 'r1', 'r2']
const GAME_BASE = Date.parse('2026-11-01T00:00:00.000Z')
const FIGURE_MAX = {
  totalDamageDealtToChampions: 60000,
  totalDamageTaken: 50000,
  timeCCingOthers: 60,
  totalHealsOnTeammates: 8000,
  totalDamageShieldedOnTeammates: 6000,
  damageDealtToBuildings: 8000,
  totalMinionsKilled: 80
}
// A figure as SGP sends it (a number), now and then left out, null or text.
const figure = max => {
  const roll = rand()
  if (roll < 0.04) return undefined
  if (roll < 0.05) return null
  if (roll < 0.06) return String(below(max))
  return below(max)
}
// A flag as SGP sends it (true or false), now and then left out or of another JSON type.
const ODD_VALUES = [undefined, null, 0, 1, '', 'x', [], {}]
const flag = (pTrue, pOdd) => {
  if (chance(pTrue)) return true
  return chance(pOdd) ? ODD_VALUES[below(ODD_VALUES.length)] : false
}
const SURRENDER = { r0: [0, 0.02], r1: [0.2, 0.1], r2: [0.92, 0.1] }

const ratingGames = []
for (let g = 0; g < 60; g++) {
  const durationRoll = rand()
  const won = chance(0.5)
  const seats = Array.from({ length: 10 }, (_, i) => `o${g}-${i}`)
  for (const [puuid, present] of [['r0', 1], ['r1', 0.9], ['r2', 0.95]]) {
    if (!chance(present)) continue
    let seat = below(10)
    while (RATED.includes(seats[seat])) seat = (seat + 1) % 10
    seats[seat] = puuid
  }
  const noKillsTeam = chance(0.1) ? (chance(0.5) ? 100 : 200) : null
  const participants = seats.map((puuid, i) => {
    const teamId = i < 5 ? 100 : 200
    const [pSurrender, pOdd] = SURRENDER[puuid] || [0.05, 0.1]
    const p = {
      puuid,
      teamId: chance(0.01) ? String(teamId) : teamId,
      win: chance(0.05) ? ODD_VALUES[below(ODD_VALUES.length)] : teamId === 100 ? won : !won,
      kills: figure(16),
      assists: figure(26)
    }
    if (teamId === noKillsTeam) p.kills = chance(0.5) ? 0 : undefined
    for (const [key, max] of Object.entries(FIGURE_MAX)) p[key] = figure(max)
    p.gameEndedInEarlySurrender = flag(pSurrender, pOdd)
    p.teamEarlySurrendered = flag(pSurrender / 2, pOdd)
    return p
  })
  ratingGames.push({
    gameMode: chance(0.04) ? 'ARAM' : MAYHEM_MODE,
    gameType: chance(0.04) ? 'CUSTOM_GAME' : MATCHED_TYPE,
    gameCreation: GAME_BASE + below(40) * 3600000,
    gameDuration: durationRoll < 0.04 ? 200 : durationRoll < 0.07 ? 300 : 900,
    participants
  })
}

// Pinned cases among the first ten games (the generator draws the same numbers either way).
const participantOf = (game, puuid) => game.participants.find(p => p.puuid === puuid)
const usableFor = (game, puuid) => {
  Object.assign(game, { gameMode: MAYHEM_MODE, gameType: MATCHED_TYPE, gameDuration: 900 })
  Object.assign(participantOf(game, puuid), { gameEndedInEarlySurrender: false, teamEarlySurrendered: false })
  return participantOf(game, puuid)
}
// r0's lowest role items tie (cc and protect both 50): the first in ROLE_ITEMS order is dropped.
Object.assign(usableFor(ratingGames[1], 'r0'), {
  totalDamageDealtToChampions: 59000,
  totalDamageTaken: 49000,
  timeCCingOthers: undefined,
  totalHealsOnTeammates: undefined
})
// r1 has no role figure at all: every role item is 50 and damage is dropped.
Object.assign(usableFor(ratingGames[3], 'r1'), {
  totalDamageDealtToChampions: undefined,
  totalDamageTaken: null,
  timeCCingOthers: 'x',
  totalHealsOnTeammates: undefined,
  totalDamageShieldedOnTeammates: undefined
})
// A team without kills: r0's kill participation is 50.
usableFor(ratingGames[5], 'r0')
for (const p of ratingGames[5].participants) if (p.teamId === participantOf(ratingGames[5], 'r0').teamId) p.kills = 0

const scoreOf = (game, puuid) => {
  const scored = gameScore(game, puuid)
  return scored && { score: scored.score, dropped: scored.dropped }
}
const ratingPlayers = [...RATED, 'nobody'].map(puuid => {
  const { rating, count } = playerRating(ratingGames, puuid)
  return {
    puuid,
    rating,
    count,
    usable: ratingGames.filter(game => gameScore(game, puuid)).length,
    scores: ratingGames.slice(0, 10).map(game => scoreOf(game, puuid))
  }
})
const noGames = playerRating(null, 'r0')

const rating = {
  constants: { mayhemMode: MAYHEM_MODE, matchedType: MATCHED_TYPE, ratingGames: RATING_GAMES, halfLifeGames: HALF_LIFE_GAMES, minGames: MIN_GAMES, neutral: NEUTRAL },
  games: ratingGames,
  players: ratingPlayers,
  noGames: { rating: noGames.rating, count: noGames.count }
}

// --- roster -------------------------------------------------------------------

const human = (puuid, summonerId, summonerName, extra = {}) => ({
  puuid,
  summonerId,
  summonerLevel: 30,
  summonerName,
  summonerInternalName: summonerName.replace(/ /g, ''),
  isBot: false,
  ...extra
})
const botMember = n => ({ puuid: '', summonerId: 0, summonerLevel: 1, summonerName: `Bot ${n}`, summonerInternalName: `Bot${n}`, isBot: true, botDifficulty: 'MEDIUM' })
const customLobby = (config, extra = {}) => ({
  partyId: 'party-1',
  localMember: { puuid: 'u1', summonerId: 101 },
  ...extra,
  gameConfig: { isCustom: true, maxTeamSize: 5, ...config }
})
const FULL_TEAMS = {
  customTeam100: [human('u1', 101, 'Ann'), botMember(1), human('u2', 102, 'Bob')],
  customTeam200: [human('u3', 103, 'Cy'), human('u4', 104, '', { summonerInternalName: 'Dee' }), botMember(2)],
  customSpectators: [human('u5', 105, 'Eve'), human('u6', 106, '', { summonerInternalName: '' })]
}
const fullLobby = customLobby(FULL_TEAMS)
const matchmadeLobby = {
  partyId: 'party-2',
  localMember: { puuid: 'u1', summonerId: 101 },
  members: [human('u1', 101, 'Ann'), human('u2', 102, 'Bob')],
  gameConfig: { isCustom: false, maxTeamSize: 5, customTeam100: [], customTeam200: [], customSpectators: [] }
}
const withoutMaxTeamSize = customLobby(FULL_TEAMS)
delete withoutMaxTeamSize.gameConfig.maxTeamSize

const rosterRead = [
  ['a custom lobby with bots and spectators', fullLobby],
  ['a matchmade lobby', matchmadeLobby],
  ['maxTeamSize absent', withoutMaxTeamSize],
  ['maxTeamSize 0', customLobby({ ...FULL_TEAMS, maxTeamSize: 0 })],
  ['maxTeamSize 3', customLobby({ ...FULL_TEAMS, maxTeamSize: 3 })],
  ['isCustom as text', customLobby({ ...FULL_TEAMS, isCustom: 'true' })],
  ['no gameConfig', { partyId: 'party-3', localMember: { puuid: 'u1' } }],
  ['no lobby', null],
  ['team lists missing, no local member', customLobby({}, { localMember: undefined })],
  [
    'odd member values',
    customLobby(
      {
        customTeam100: [
          { puuid: 'u7', isBot: 0, summonerName: 'Gus' },
          { puuid: 'u8', summonerId: 108, isBot: 1, summonerName: 'Hal' },
          { puuid: 'u9', summonerId: 109, isBot: '', summonerName: '', summonerInternalName: 'Ivy' }
        ],
        customTeam200: [{ puuid: 'u10', summonerId: 110, summonerName: null, summonerInternalName: 'Jo' }],
        customSpectators: [{ puuid: 'u11', summonerId: 111 }, { puuid: 'u12', summonerId: 112, isBot: true, summonerName: 'Bot 3' }]
      },
      { partyId: undefined, localMember: { puuid: '' } }
    )
  ]
].map(([name, lobby]) => ({ name, lobby, roster: readRoster(lobby), localPuuid: localPuuidOf(lobby) }))

const rosterOutdated = [
  [fullLobby, ['u1', 'u2'], ['u3', 'u4']],
  [fullLobby, ['u3', 'u4'], ['u1', 'u2']],
  [fullLobby, ['u1', 'u2'], ['u3']],
  // As many as are seated, but one of them is a spectator.
  [fullLobby, ['u1', 'u2'], ['u3', 'u5']],
  [fullLobby, ['u1', 'u2', 'u5'], ['u3', 'u4']],
  [fullLobby, ['u1', 'u2'], ['u3', 'u4', 'u1']],
  [fullLobby, ['u1', 'u1', 'u2'], ['u3', 'u4']],
  [fullLobby, ['u1'], ['u2', 'u3', 'u4', 'zz']],
  [fullLobby, [], []],
  [customLobby({}), [], []],
  [customLobby({}), ['u1'], []]
].map(([lobby, blue, red]) => ({ lobby, blue, red, outdated: comparePlacement(readRoster(lobby).players, { blue, red }).outdated }))

const PLACE_NAMES = { u1: 'Ann#NA1', u2: 'Bob#NA1', u3: 'Me#NA1', u4: 'Cy#KR1', u5: 'Me#EUW', u6: 'Eve#NA1' }
const placeLobby = customLobby({
  customTeam100: [human('u1', 101, 'Ann'), human('u2', 102, 'Bob'), botMember(1), human('u3', 103, 'Me')],
  customTeam200: [human('u4', 104, 'Cy'), human('u5', 105, 'Me')],
  customSpectators: [human('u6', 106, 'Eve')]
})
// Two members share one full name; a member without a tag shares its game name with another.
const TWIN_NAMES = { u1: 'Twin#NA1', u2: 'Twin#NA1', u3: 'Me', u4: 'Me#EUW', u5: 'Solo#KR1' }
const twinLobby = customLobby({
  customTeam100: [human('u1', 101, 'Twin'), human('u3', 103, 'Me')],
  customTeam200: [human('u2', 102, 'Twin'), human('u4', 104, 'Me'), human('u5', 105, 'Solo')],
  customSpectators: []
})
const rosterMoves = [
  ['full names', placeLobby, PLACE_NAMES, { team1: ['Ann#NA1', 'Cy#KR1'], team2: ['Bob#NA1', 'Me#NA1'] }],
  ['unique short names', placeLobby, PLACE_NAMES, { team1: ['Cy', 'Ann'], team2: ['Bob'] }],
  // 'Me' is Me#NA1 (blue) or Me#EUW (red): it moves nobody; the first of them would move to red.
  ['an ambiguous short name with Me#NA1 and Me#EUW in the lobby', placeLobby, PLACE_NAMES, { team1: ['Cy'], team2: ['Me', 'Me#NA1'] }],
  ['an unknown name', placeLobby, PLACE_NAMES, { team1: ['Zed', 'Zed#NA1'], team2: ['Ann#EUW', 'Bob'] }],
  ['a spectator to move', placeLobby, PLACE_NAMES, { team1: ['Eve'], team2: [] }],
  ['a puuid split', placeLobby, PLACE_NAMES, { blue: ['u4', 'u1', 'u5', 'zz'], red: ['u2', 'u3', 'u6', 'u4'] }],
  ['a player named twice', placeLobby, PLACE_NAMES, { team1: ['Cy', 'Cy#KR1'], team2: ['Cy'] }],
  // Twin#NA1 is u1 (blue) or u2 (red): neither form moves anyone; the first of them would move to red.
  ['two members with one full name', twinLobby, TWIN_NAMES, { team1: ['Solo'], team2: ['Twin#NA1', 'Twin'] }],
  ['a full name without a tag', twinLobby, TWIN_NAMES, { team1: ['Me#EUW'], team2: ['Me'] }],
  ['a puuid split with shared names', twinLobby, TWIN_NAMES, { blue: ['u2', 'u4'], red: ['u1', 'u3'] }],
  ['no split', placeLobby, PLACE_NAMES, null],
  ['not a custom lobby', matchmadeLobby, PLACE_NAMES, { team1: [], team2: ['Ann'] }]
].map(([name, lobby, names, split]) => {
  const roster = readRoster(lobby)
  const nameOf = id => names[id]
  const everyone = roster ? [...roster.players, ...roster.spectators].map(m => m.puuid) : []
  return {
    name,
    lobby,
    names,
    split,
    moves: pendingMoves(split, roster, nameOf),
    wrongTeam: wrongTeamPlayers(split, roster, nameOf),
    labels: roster ? splitNames({ blue: everyone, red: [] }, roster, nameOf).team1 : null
  }
})

setLanguage('en')
const rosterDisplayNames = [
  [{ gameName: 'Ann', tagLine: 'NA1' }, 'Fallback'],
  [{ gameName: 'Ann', tagLine: '' }, 'Fallback'],
  [{ gameName: 'Ann' }, 'Fallback'],
  [{ gameName: '', tagLine: 'NA1' }, 'Fallback'],
  [{ tagLine: 'NA1' }, ''],
  [null, 'Fallback'],
  [null, ''],
  [null, null]
].map(([summoner, fallback]) => ({
  gameName: summoner && summoner.gameName !== undefined ? summoner.gameName : null,
  tagLine: summoner && summoner.tagLine !== undefined ? summoner.tagLine : null,
  fallback,
  name: displayName(summoner, fallback)
}))

const roster = {
  read: rosterRead,
  outdated: rosterOutdated,
  pendingMoves: rosterMoves,
  displayName: { unknown: t('unknownPlayer'), cases: rosterDisplayNames }
}

// --- history ------------------------------------------------------------------

const ENDPOINT = 'https://player-preferences-usw2.pp.sgp.pvp.net'
const sgpBase = [
  ENDPOINT,
  `${ENDPOINT}/`,
  ENDPOINT.toUpperCase(),
  'https://Player-Preferences-EUC1.pp.sgp.pvp.net',
  ENDPOINT.replace('https://', 'http://'),
  'https://example.com',
  `${ENDPOINT}.example.com`,
  `${ENDPOINT}//`,
  `${ENDPOINT}/x`,
  // JS $ (no m flag) does not match before a final line break.
  `${ENDPOINT}\n`,
  ` ${ENDPOINT}`,
  'https://player-preferences-.pp.sgp.pvp.net',
  'https://player-preferences-us_w2.pp.sgp.pvp.net',
  null,
  ''
].map(endpoint => ({ endpoint, base: sgpBaseFrom(endpoint) }))

// Games as the client's /lol-match-history/v1/games/<id> sends them (with fields fromClientGame does not read).
const clientIdentity = (participantId, puuid, gameName) => ({
  participantId,
  player: { accountId: 0, currentPlatformId: 'NA1', gameName, tagLine: 'NA1', platformId: 'NA1', profileIcon: 29, puuid, summonerId: 0, summonerName: '' }
})
const clientParticipant = (participantId, teamId, championId, stats) => ({
  participantId,
  teamId,
  championId,
  spell1Id: 32,
  spell2Id: 4,
  stats: { participantId, goldEarned: 12000, largestMultiKill: 2, totalHeal: 4100, ...stats },
  timeline: { participantId, lane: 'NONE', role: 'NONE' }
})
const fullStats = (win, kills, deaths, assists, damage, taken, cc, turrets, minions) => ({
  win,
  kills,
  deaths,
  assists,
  totalDamageDealtToChampions: damage,
  totalDamageTaken: taken,
  timeCCingOthers: cc,
  damageDealtToTurrets: turrets,
  totalMinionsKilled: minions,
  gameEndedInEarlySurrender: false,
  teamEarlySurrendered: false
})
const clientGames = [
  {
    gameId: 5401234567,
    platformId: 'NA1',
    gameCreation: 1765353600000,
    gameCreationDate: '2025-12-10T08:00:00.000Z',
    gameDuration: 1043,
    gameMode: 'KIWI',
    gameType: 'MATCHED_GAME',
    queueId: 2400,
    mapId: 12,
    teams: [{ teamId: 100, win: 'Win' }, { teamId: 200, win: 'Fail' }],
    participants: [
      clientParticipant(1, 100, 64, fullStats(true, 12, 5, 19, 41250, 30111, 31, 2210, 41)),
      clientParticipant(2, 100, 117, fullStats(true, 2, 3, 33, 9800, 14020, 66, 0, 12)),
      clientParticipant(3, 200, 22, fullStats(false, 9, 8, 11, 38200, 21900, 12, 950, 55)),
      clientParticipant(4, 200, 266, fullStats(false, 4, 10, 14, 22760, 52310, 48, 310, 29))
    ],
    participantIdentities: [
      clientIdentity(1, 'pA1', 'Ann'),
      clientIdentity(2, 'pA2', 'Bob'),
      clientIdentity(3, 'pA3', 'Cy'),
      clientIdentity(4, 'pA4', 'Dee')
    ]
  },
  // Missing stats (absent stays absent, null stays null), no gameDuration, and odd identities.
  {
    gameId: 5401239999,
    gameCreation: 1765357200000,
    gameMode: 'KIWI',
    gameType: 'CUSTOM_GAME',
    participants: [
      { participantId: 1, teamId: 100, championId: 64, stats: { win: true, kills: 0, deaths: null, assists: 3, totalDamageDealtToChampions: 1000, totalMinionsKilled: 9 } },
      { participantId: 2, teamId: 100, championId: 7 },
      { participantId: 3, teamId: 200, stats: null },
      { participantId: 4, teamId: 200, championId: 99, stats: { win: false, damageDealtToTurrets: 0, gameEndedInEarlySurrender: true } }
    ],
    participantIdentities: [
      clientIdentity(1, 'pB1', 'Ann'),
      // A later identity with no puuid takes the earlier one away.
      { participantId: 1, player: {} },
      clientIdentity(2, 'pB2-first', 'Bob'),
      // The later identity with the same participantId wins.
      clientIdentity(2, 'pB2', 'Bob'),
      // A text participantId is another key than the number 3.
      clientIdentity('3', 'pB3-text-id', 'Cy'),
      { participantId: 4, player: null }
    ]
  }
].map(game => ({ game, result: fromClientGame(game) }))

const history = { sgpBase, fromClientGame: clientGames }

const data = {
  plugin: VERSION,
  postCode: { sha256, nonce, sign, verify },
  teamLines: { parse, format, unknownPlayer, sign: teamSign },
  time: { parse: time },
  teamPosts,
  shuffleLock,
  teams,
  rating,
  roster,
  history
}

mkdirSync(dirname(outPath), { recursive: true })
writeFileSync(outPath, `${JSON.stringify(data, null, 1)}\n`)
console.log(`wrote ${outArg} (plugin ${VERSION})`)
