// Pure functions from the embedded page. The xUnit test runs the same vectors through the provider.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';
const page = readFileSync('Configuration/configPage.html', 'utf8');
const source = page.slice(page.indexOf('const strings ='), page.indexOf('const page = document'));
const {strings, localeOf, order, codes} = runInNewContext(source + '\n({strings,localeOf,order,codes})');
for (const name of ['nl','nl-BE','NL-nl','nl_BE']) assert.equal(localeOf(name),'nl');
for (const name of ['en-US',undefined,'de-DE','nld','']) assert.equal(localeOf(name),'en');
for (const [,id] of page.matchAll(/data-t="([^"]+)"/g)) assert.ok(strings[id], id);
for (const pair of Object.values(strings)) assert.ok(pair.length === 2 && pair.every(s => s.trim()));
for (const text of ['<script>', 'en/GB','x'.repeat(513)]) assert.equal(codes(text),null);
const cases = JSON.parse(readFileSync('tests/priorities.json','utf8'));
for (const {Settings,Type,Order} of cases) {
    const config = {IncludeNoLanguageForLogos:true,IncludeNoLanguageForBackdrops:true,OriginalLanguageLast:true,...Settings};
    assert.deepEqual([...order(config,Type)],Order);
}
console.log('EN/NL, validation and %d shared priority cases passed', cases.length);
