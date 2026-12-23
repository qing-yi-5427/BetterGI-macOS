"""事件只接收程序确认的字段。模板不读取环境变量、原始识别文字或任意属性。"""
from pathlib import Path
from string import Formatter
import json

DEFAULT = Path(__file__).with_name('notify-defaults.json')
CUSTOM = Path.home()/'Library/Application Support/BetterGI-Daily/notify-template.json'
REQUIRED = {'issue', 'exit_pending', 'domain_unknown', 'domain_teleport', 'domain_timeout', 'domain_receipt', 'resin_unknown',
            'resin_partial', 'mail_pending', 'dispatch_pending', 'blessing_pending',
            'extra_inferred', 'extra_unconfirmed', 'recovery', 'recovery_many', 'recovery_stock', 'recovery_short', 'recovery_login', 'blocked'}

def fields(value):
    if not isinstance(value, str) or not value.strip() or len(value)>160 or any(ord(c)<32 for c in value):
        raise ValueError('模板须为简短单行')
    names=set()
    for _, name, spec, conversion in Formatter().parse(value):
        if name is None: continue
        if not name.isidentifier() or spec or conversion:
            raise ValueError('只允许字段名')
        names.add(name)
    return names

def load(path=None):
    data=json.loads(DEFAULT.read_text(encoding='utf-8'))
    path=path or CUSTOM
    if not path.exists():return data
    try:
        if path.stat().st_size>32000:raise ValueError()
        cfg=json.loads(path.read_text(encoding='utf-8'))
        if not isinstance(cfg,dict) or set(cfg)-set(data):raise ValueError()
        title=cfg.get('title',data['title'])
        if fields(title)!={'status','time'} or not title.startswith('【原神'):raise ValueError()
        order=cfg.get('order',data['order'])
        hidden=cfg.get('hidden',data['hidden'])
        if (not isinstance(order,list) or len(order)!=len(set(order)) or set(order)-set(data['order'])
                or not isinstance(hidden,list) or set(hidden)-(set(data['lines'])|set(data['order']))):raise ValueError()
        result=dict(title=title,order=order+[k for k in data['order'] if k not in order],hidden=hidden)
        for key in ('status','lines'):
            values=cfg.get(key,{})
            if not isinstance(values,dict) or set(values)-set(data[key]):raise ValueError()
            for k,v in values.items():
                present=fields(v)
                valid=fields(data[key][k])
                if present-valid or (k in REQUIRED and not valid<=present):raise ValueError()
            result[key]=dict(data[key],**values)
        return result
    except (ValueError,TypeError,OSError,UnicodeError,AttributeError):
        print('通知模板无效，本轮使用内置通用模板',flush=True)
        return data

class Notice:
    def __init__(self,config=None):
        self.config=config or load()
        self.items={name:[] for name in self.config['order']}
        self.footer=[]
        self.protected=set()
    def title(self,status,time):
        return self.config['title'].format(status=self.config['status'][status],time=time)
    def line(self,event,**values):
        if event not in REQUIRED and event in self.config['hidden']:return ''
        return self.config['lines'][event].format(**values)
    def add(self,event,**values):
        group=event.split('_',1)[0]
        if event not in REQUIRED and group in self.config['hidden']:return
        line=self.line(event,**values)
        if line:
            if event in REQUIRED:self.protected.add(line)
            self.items.get(group,self.footer).append(line)
    def render(self,status,label):
        head=self.title(status,label)
        tail=list(self.footer)
        body=[line for group in self.config['order'] for line in self.items[group]]
        while len('\n'.join([head]+body+tail))>980:
            removable=[i for i,line in enumerate(body) if line not in self.protected]
            if not removable:break
            body.pop(removable[-1])
        return '\n'.join([head]+body+tail)
