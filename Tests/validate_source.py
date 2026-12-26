"""Static checks, not a C# build or RimWorld integration test.
Run with Python 3 and pygments installed: python Tests/validate_source.py
"""
from pathlib import Path
from xml.etree import ElementTree as ET
from pygments.lexers.dotnet import CSharpLexer
from pygments.token import Comment, String
import re
r = Path(__file__).resolve().parents[1]
xml = list(r.rglob('*.xml'))
for p in xml:
    ET.parse(p)
lang = [r/'Languages'/l/'Keyed/Keys.xml' for l in ['English','Ukrainian (Українська)']]
keys = [{x.tag for x in ET.parse(p).getroot()} for p in lang]
assert keys[0] == keys[1], (keys[0]-keys[1],keys[1]-keys[0])
assert all(len(ET.parse(p).getroot()) == len(k) for p,k in zip(lang,keys))
cs = list((r/'Source').glob('*.cs'))
lit = set()
pairs = {')':'(', ']':'[', '}':'{'}
for p in cs:
    s = p.read_text()
    lit.update(re.findall(r'"(PP_[A-Za-z0-9_]+)"\s*\.Translate\(',s))
    stack = []
    for t,val in CSharpLexer().get_tokens(s):
        if t in Comment or t in String:
            continue
        for c in val:
            if c in '([{':
                stack.append(c)
            elif c in pairs:
                assert stack and stack.pop() == pairs[c], (p,c,stack)
    assert not stack,(p,stack)
assert lit <= keys[0], lit-keys[0]
print(f'{len(xml)} XML; {len(keys[0])} EN/UA keys; {len(cs)} C# delimiter checks; {len(lit)} literal Translate keys verified')

# Independent arithmetic regression model, not execution of C#.
def price_step(mult, sold, have):
    if sold > 0:
        mult *= 1 + .08 * sold / max(1,sold+have)
    elif have > 0:
        mult *= .94
    else:
        mult += (1.15-mult)*.10
    return max(.65,min(1.60,mult))

assert price_step(1.15,10,5)>1.15
assert price_step(1.15,0,10)<1.15
assert price_step(1.60,100,0)==1.60
assert price_step(.65,0,100)==.65
assert .65<price_step(.65,0,0)<1.15

def trade(buyer,seller,treasury,n,public=False,staged=True):
    if not staged or n<=0 or n>buyer or (treasury if public else seller)>2**31-1-n:
        return buyer,seller,treasury
    return buyer-n,seller+(0 if public else n),treasury+(n if public else 0)

for public in [True,False]:
    before=(100,25,10)
    after=trade(*before,20,public=public)
    assert sum(before)==sum(after)
    assert after==(80,25,30) if public else after==(80,45,10)
    assert trade(*before,101,public=public)==before
    assert trade(*before,20,public=public,staged=False)==before
assert trade(100,2**31-5,0,20)==(100,2**31-5,0)
assert trade(100,0,2**31-5,20,public=True)==(100,0,2**31-5)
print('Independent arithmetic model: price bounds, stock response, private/public conservation, insufficient funds, failed staging, overflow passed.')
