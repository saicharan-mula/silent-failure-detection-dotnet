"""Independent checks of the stored observations and confusion matrices."""
import csv
from pathlib import Path

def read(name):
    with open(Path('out') / name, newline='') as f:
        return list(csv.DictReader(f))

rows = read('cases.csv')
modes = 'clean lag3 lag9 noOrder noPayment replay drift badQuote'.split()
assert len(rows) == 800
for index, row in enumerate(rows):
    mode = modes[index % 8]
    price = 1000 + index // 8 * 10
    discounted = price * 90 // 100
    charge = price if mode in ('drift', 'badQuote') else discounted
    expected = [index+1, mode, price, price if mode=='badQuote' else discounted,
                200, 'False', '' if mode=='noOrder' else charge,
                {'lag3':3,'lag9':9,'noOrder':''}.get(mode,0),
                '' if mode=='noPayment' else charge, 2 if mode=='replay' else 1]
    assert list(row.values()) == list(map(str,expected)), (row,expected)
results = read('results.csv')
targets = {'http':0,'agreement':300,'quote':400,'policy':500}
assert len(results)==20
for age in (0,3,5,9,10):
    for rule,tp in targets.items():
        fp = 0 if rule=='http' else 100 * ((age<3)+(age<9))
        expected = list(map(str,[age,rule,tp,fp,500-tp,300-fp]))
        assert sum(list(r.values())==expected for r in results)==1, expected
print('PASS: 800 fixture rows and 20 confusion matrices')
for name in ['cases.csv','results.csv']:
    assert (Path('out')/name).read_text()==(Path('evidence')/name).read_text(),name
print('PASS: both CSVs match the reference run')
