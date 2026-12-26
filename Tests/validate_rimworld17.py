"""Check packaging and build configuration (not a game API test)."""
from pathlib import Path
import xml.etree.ElementTree as ET

r = Path(__file__).resolve().parents[1]
load = ET.parse(r / 'LoadFolders.xml').getroot()
for version in ('1.6', '1.7'):
    assert [n.text for n in load.find('v' + version)] == ['/', version]
    assert version in [n.text for n in ET.parse(r / 'About/About.xml').find('supportedVersions')]
    for dll in (r / version / 'Assemblies').glob('*.dll'):
        assert dll.name == 'PrivateProperty.dll', dll
for folder in ('Defs', 'Patches'):
    old = r / '1.6' / folder
    new = r / '1.7' / folder
    assert {p.relative_to(old) for p in old.rglob('*.xml')} == {p.relative_to(new) for p in new.rglob('*.xml')}
    for p in old.rglob('*.xml'):
        assert p.read_bytes() == (new / p.relative_to(old)).read_bytes(), p
project = ET.parse(r / 'Source/PrivateProperty.csproj').getroot()
targets = {n.attrib.get('Condition'): n.text for n in project.findall('./PropertyGroup/TargetFramework')}
assert targets == {"'$(RimWorldVersion)' == '1.7'": 'net10.0', "'$(RimWorldVersion)' == '1.6'": 'net472'}
assert project.find('./PropertyGroup/OutputPath').text == '../$(RimWorldVersion)/Assemblies/'
assert project.find('./PropertyGroup/CopyLocalLockFileAssemblies').text == 'false'
refs = [n for g in project.findall('ItemGroup') for n in g.findall('PackageReference')]
assert any(n.get('Include') == 'Krafs.Rimworld.Ref' and n.get('Version') == '1.7.5041' for n in refs)
assert any(n.get('Include') == 'Lib.Harmony' and n.get('Version') == '3.0.0-rc.11' for n in refs)
assert all(n.get('ExcludeAssets') == 'runtime' for n in refs)
local = next(g for g in project.findall('ItemGroup') if g.get('Condition') == "'$(RimWorldVersion)' == '1.7' and '$(RimWorldPath)' != ''")
assert {n.get('Include') for n in local.findall('Reference')} == {'Assembly-CSharp', 'Waylith', 'UnityStubs'}
assert 'PatchAll(typeof(PPInit).Assembly)' in (r / 'Source/Patches.cs').read_text()
print('1.6/1.7 folder isolation, identical XML content, framework and dependency separation verified.')
