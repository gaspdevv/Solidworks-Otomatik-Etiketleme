"""Pure input validation; no network, database or filesystem operations."""
import base64
import gzip
import hashlib
import json
import re
import unicodedata
import uuid
import zipfile
import zlib
from io import BytesIO

from PIL import Image

MAX_FILE = 50 * 1024 * 1024
MAX_TOTAL = 60 * 1024 * 1024
ASSEMBLY_MAX_FILE = 180 * 1024 * 1024
ASSEMBLY_MAX_TOTAL = 256 * 1024 * 1024
# Keep the Base64 JSON body below Odoo's 128 MiB request limit.
ASSEMBLY_MAX_TRANSFER = 94 * 1024 * 1024
EXTENSIONS = {
    'pdf': ('.pdf',), 'step': ('.step', '.stp'), 'dxf': ('.dxf',),
    'jpg': ('.jpg', '.jpeg'), 'parasolid': ('.x_t', '.x_b'), 'stl': ('.stl',),
    'native': ('.sldprt', '.sldasm', '.zip'), 'edrawings': ('.eprt', '.easm'),
}
DRIVE_FILE_TYPES = {'pdf', 'step', 'jpg', 'native', 'edrawings'}

def validate_jpeg(data):
    if len(data) > 10 * 1024 * 1024:
        raise ValueError('Ürün görseli en fazla 10 MB olabilir.')
    try:
        with Image.open(BytesIO(data), formats=['JPEG']) as image:
            if image.width * image.height > 16_000_000:
                raise ValueError('Ürün görseli en fazla 16 megapiksel olabilir.')
            image.load()
    except (OSError, Image.DecompressionBombError) as error:
        raise ValueError('Ürün görseli okunabilir bir JPEG olmalıdır.') from error

def reference(value):
    if not isinstance(value, str):
        raise ValueError('Yayın için geçerli bir dosya adı kullanın.')
    key = unicodedata.normalize('NFC', value.strip()).translate(str.maketrans(
        'abcdefghijklmnopqrstuvwxyzçğıöşü', 'ABCDEFGHIJKLMNOPQRSTUVWXYZÇĞIÖŞÜ',
    ))
    if (not key or len(key.encode('utf-16-le', errors='surrogatepass')) > 240 or key.endswith('.')
            or any(char in '\\/:*?"<>|' or unicodedata.category(char) in ('Cc', 'Cs') for char in key)
            or re.match(r'^(?:CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|$)', key)):
        raise ValueError('Yayın için geçerli bir dosya adı kullanın.')
    return key


def file_reference(filename):
    return reference(filename.rsplit('.', 1)[0])

def matches_file_reference(filename, code):
    file_code = file_reference(filename)
    return file_code == code or (
        len(file_code) > len(code) + 1
        and file_code.startswith(code + '_')
    )

def validate_tree(payload):
    if not isinstance(payload, dict):
        raise ValueError('Montaj yayını geçersiz.')
    try:
        request_id = str(uuid.UUID(payload.get('request_id', '')))
    except (ValueError, TypeError, AttributeError):
        raise ValueError('Yayın işlem kimliği geçersiz.') from None
    root = reference(payload.get('root'))
    items = payload.get('nodes')
    if not isinstance(items, list) or not 1 <= len(items) <= 5000:
        raise ValueError('Montaj ağacı 1 ile 5000 farklı ürün içermelidir.')
    inventory = payload.get('inventory', {})
    if not isinstance(inventory, dict) or set(inventory) - {'category_id', 'mto', 'weight', 'volume'}:
        raise ValueError('Montaj stok seçenekleri geçersiz.')
    if 'category_id' in inventory and (type(inventory['category_id']) is not int or inventory['category_id'] <= 0):
        raise ValueError('Kategori seçimi geçersiz.')
    if 'mto' in inventory and type(inventory['mto']) is not bool:
        raise ValueError('Rota seçimi geçersiz.')
    for field in ('weight', 'volume'):
        if field in inventory and (type(inventory[field]) not in (int, float) or not 0 <= inventory[field] <= 1e12):
            raise ValueError('Ağırlık ve hacim geçersiz.')
    centers = payload.get('operation_workcenter_ids', [])
    if not isinstance(centers, list) or len(centers) > 50 or any(type(center) is not int or center <= 0 for center in centers):
        raise ValueError('İş merkezi seçimi geçersiz.')
    nodes = {}
    for item in items:
        if not isinstance(item, dict):
            raise ValueError('Montaj bileşeni geçersiz.')
        code = reference(item.get('code'))
        name, assembly, children = item.get('name'), item.get('assembly'), item.get('children')
        if (code in nodes or not isinstance(name, str) or not 1 <= len(name.strip()) <= 256
                or type(assembly) is not bool or not isinstance(children, dict) or (children and not assembly)):
            raise ValueError('Montaj bileşeni geçersiz veya yinelenmiş: ' + code)
        edges = {}
        for child, qty in children.items():
            child = reference(child)
            if child in edges or type(qty) is not int or not 1 <= qty <= 1_000_000:
                raise ValueError('Bileşen miktarı geçersiz: ' + child)
            edges[child] = qty
        nodes[code] = {'name': name.strip(), 'assembly': assembly, 'children': edges}
    if root not in nodes or not nodes[root]['assembly']:
        raise ValueError('Ana montaj bulunamadı.')
    order, visiting, finished = [], set(), set()
    def visit(code):
        if code in visiting or len(visiting) >= 100:
            raise ValueError('Montaj ağacında döngü veya çok derin bir yapı var.')
        if code in finished:
            return
        if code not in nodes:
            raise ValueError('Montaj ağacında eksik bileşen: ' + code)
        visiting.add(code)
        for child in nodes[code]['children']:
            visit(child)
        visiting.remove(code)
        finished.add(code)
        order.append(code)
    visit(root)
    if len(order) != len(nodes):
        raise ValueError('Ana montaja bağlı olmayan ürünler var.')
    return root, order, nodes, request_id

def validate(payload, read_previous_file=None, *, tree_document=None):
    if not isinstance(payload,dict):raise ValueError('Yayın paketi geçersiz.')
    code=reference(payload.get('reference'))
    name=payload.get('name')
    if not isinstance(name,str) or not 1<=len(name.strip())<=256:raise ValueError('Ürün açıklaması 1–256 karakter olmalıdır.')
    revision=payload.get('revision','')
    if not isinstance(revision,str) or len(revision)>40:raise ValueError('Revizyon en fazla 40 karakter olmalıdır.')
    try:request_id=str(uuid.UUID(payload.get('request_id','')))
    except (ValueError,TypeError,AttributeError):raise ValueError('Yayın işlem kimliği geçersiz.') from None
    files=payload.get('files')
    if not isinstance(files, dict) or any(not isinstance(key, str) for key in files):
        raise ValueError('Dosya listesi geçersiz.')
    native = files.get('native')
    assembly = (
        (tree_document == 'assembly' or DRIVE_FILE_TYPES <= files.keys()) and isinstance(native, dict)
        and isinstance(native.get('filename'), str) and native['filename'].lower().endswith(('.zip', '.sldasm'))
    )
    if tree_document:
        assembly = tree_document == 'assembly'
    max_file = ASSEMBLY_MAX_FILE if assembly else MAX_FILE
    max_total = ASSEMBLY_MAX_TOTAL if assembly else MAX_TOTAL
    max_transfer = ASSEMBLY_MAX_TRANSFER if assembly else MAX_TOTAL
    checked={};total=0;transfer_total=0
    filenames = set()
    for key,item in files.items():
        if not isinstance(item,dict):raise ValueError('Dosya bilgileri geçersiz.')
        filename=item.get('filename','')
        kind, separator, variant = key.partition(':')
        if kind not in EXTENSIONS or (separator and (
                kind == 'jpg' or (not tree_document and kind not in files) or variant != filename)):
            raise ValueError('Dosya türü veya ek dosya anahtarı geçersiz.')
        if not isinstance(filename,str) or len(filename)>180 or any(c in filename for c in '/\\\r\n\x00') or not filename.lower().endswith(EXTENSIONS[kind]):raise ValueError('Dosya adı veya uzantısı geçersiz: '+kind)
        normalized_name = unicodedata.normalize('NFC', filename).casefold()
        if normalized_name in filenames:
            raise ValueError('Aynı dosya adı birden fazla gönderildi: ' + filename)
        filenames.add(normalized_name)
        if not matches_file_reference(filename, code):raise ValueError('Dosya referansı ürün adıyla eşleşmiyor: '+filename)
        document_type = tree_document or (('assembly' if assembly else 'part') if separator else None)
        if document_type and kind in ('native', 'edrawings'):
            suffix = {
                ('assembly', 'native'): ('.sldasm', '.zip'), ('assembly', 'edrawings'): '.easm',
                ('part', 'native'): '.sldprt', ('part', 'edrawings'): '.eprt',
            }[document_type, kind]
            if not filename.lower().endswith(suffix):
                raise ValueError('Dosyanın belge türü uyuşmuyor: ' + filename)
        claimed = item.get('sha256')
        if not isinstance(claimed, str) or not re.fullmatch(r'[0-9a-fA-F]{64}', claimed):
            raise ValueError('Dosya bütünlüğü doğrulanamadı: '+filename)
        encoded = item.get('content')
        encoding = item.get('encoding')
        reuse = item.get('reuse') is True
        if reuse:
            if not assembly or not read_previous_file or encoded is not None or encoding is not None:
                raise ValueError('Önceki dosya referansı geçersiz: ' + filename)
            data = read_previous_file(code, key, filename, claimed.lower(), min(max_file, max_total - total))
        else:
            wire_file_limit = min(max_file, max_transfer - transfer_total)
            if not isinstance(encoded,str) or len(encoded)>((wire_file_limit+2)//3)*4:raise ValueError(f'{filename} aktarım boyutu sınırını aşıyor.')
            try:data=base64.b64decode(encoded,validate=True)
            except (ValueError,TypeError):raise ValueError('Dosya aktarımı geçersiz: '+filename) from None
            transfer_total += len(data)
            if transfer_total > max_transfer:
                raise ValueError('Yayın paketi aktarım boyutu sınırını aşıyor.')
            if encoding is not None:
                if encoding != 'gzip' or not assembly:
                    raise ValueError('Dosya aktarım biçimi geçersiz: ' + filename)
                try:
                    with gzip.GzipFile(fileobj=BytesIO(data)) as stream:
                        data = stream.read(min(max_file, max_total - total) + 1)
                except (OSError, EOFError, zlib.error):
                    raise ValueError('Sıkıştırılmış dosya okunamadı: ' + filename) from None
        total+=len(data)
        if not data or len(data)>max_file or total>max_total:raise ValueError(f'Dosya en fazla {max_file // 1048576} MB, yayın paketi toplam {max_total // 1048576} MB olabilir.')
        digest=hashlib.sha256(data).hexdigest()
        if claimed.lower()!=digest:
            raise ValueError('PRONOM_REUSE_UNAVAILABLE' if reuse else 'Dosya bütünlüğü doğrulanamadı: '+filename)
        if kind=='pdf' and (not data.startswith(b'%PDF-') or b'%%EOF' not in data[-4096:]):raise ValueError('PDF dosyası geçersiz veya tamamlanmamış.')
        if kind=='step' and (b'ISO-10303-21;' not in data[:4096].upper() or b'END-ISO-10303-21;' not in data[-4096:].upper()):raise ValueError('STEP dosyası geçersiz veya tamamlanmamış.')
        if kind=='jpg':validate_jpeg(data)
        if separator and kind == 'native' and filename.lower().endswith('.zip'):
            validate_assembly_zip(data, code)
        checked[key] = {'filename': filename, 'sha256': digest, 'size': len(data), 'data': data}
    manifest={kind:{k:f[k] for k in ('filename','sha256','size')} for kind,f in checked.items()}
    content={'reference':code,'name':name.strip(),'revision':revision.strip(),'files':manifest}
    inventory = {}
    if 'inventory' in payload:
        raw = payload['inventory']
        if not isinstance(raw, dict) or raw.keys() - {'weight', 'volume', 'route_ids', 'mto', 'category_id', 'dimensions_mm'}:
            raise ValueError('Stok bilgileri geçersiz.')
        for field in ('weight', 'volume'):
            if field in raw:
                value = raw[field]
                if type(value) not in (int, float) or not 0 <= value <= 1e12:
                    raise ValueError('Ağırlık ve hacim sıfır veya pozitif bir sayı olmalıdır.')
                inventory[field] = float(value)
        if 'dimensions_mm' in raw:
            dimensions = raw['dimensions_mm']
            if (not isinstance(dimensions, list) or len(dimensions) != 3
                    or any(type(value) not in (int, float) or not 0 < value <= 1e9 for value in dimensions)):
                raise ValueError('Ebatlar milimetre cinsinden üç pozitif sayı olmalıdır.')
            inventory['dimensions_mm'] = [float(value) for value in dimensions]
        if 'route_ids' in raw:
            routes = raw['route_ids']
            if not isinstance(routes, list) or len(routes) > 1000 or any(
                type(route) is not int or not 0 < route <= 2147483647 for route in routes
            ):
                raise ValueError('Rota seçimi geçersiz.')
            inventory['route_ids'] = sorted(set(routes))
        if 'mto' in raw:
            if type(raw['mto']) is not bool or 'route_ids' in raw:
                raise ValueError('MTO rota seçimi geçersiz.')
            inventory['mto'] = raw['mto']
        if 'category_id' in raw:
            category_id = raw['category_id']
            if type(category_id) is not int or not 0 < category_id <= 2147483647:
                raise ValueError('Ürün kategorisi geçersiz.')
            inventory['category_id'] = category_id
        if inventory:
            content['inventory'] = inventory
    workcenter_ids = None
    if 'operation_workcenter_ids' in payload:
        workcenter_ids = payload['operation_workcenter_ids']
        if 'operation' in payload or not isinstance(workcenter_ids, list) or not 1 <= len(workcenter_ids) <= 50 or any(
            type(center) is not int or not 0 < center <= 2147483647 for center in workcenter_ids
        ):
            raise ValueError('İşlem sırasına göre 1–50 geçerli iş merkezi seçin.')
        if not DRIVE_FILE_TYPES <= checked.keys():
            raise ValueError('Drive yayınında beş dosyanın tamamı gereklidir.')
        content['operation_workcenter_ids'] = workcenter_ids
    if not tree_document and DRIVE_FILE_TYPES <= checked.keys():
        is_assembly = checked['native']['filename'].lower().endswith(('.zip', '.sldasm'))
        if is_assembly != checked['edrawings']['filename'].lower().endswith('.easm'):
            raise ValueError('SolidWorks ve eDrawings dosyalarının belge türü eşleşmiyor.')
        if checked['native']['filename'].lower().endswith('.zip'):
            validate_assembly_zip(checked['native']['data'], code)
    if tree_document == 'assembly' and 'native' in checked and checked['native']['filename'].lower().endswith('.zip'):
        try:
            with zipfile.ZipFile(BytesIO(checked['native']['data'])) as archive:
                if not any('/' not in entry.filename and '\\' not in entry.filename
                           and entry.filename.lower().endswith('.sldasm')
                           and matches_file_reference(entry.filename, code) for entry in archive.infolist()):
                    raise ValueError('Montaj ZIP’inde ana SLDASM dosyası bulunamadı.')
        except zipfile.BadZipFile as error:
            raise ValueError('SolidWorks montaj arşivi okunamadı.') from error
    operation = None
    if 'operation' in payload:
        raw = payload['operation']
        if not isinstance(raw, dict) or set(raw) != {'name', 'workcenter_id'}:
            raise ValueError('Reçete operasyonu geçersiz.')
        operation_name = raw['name']
        center = raw['workcenter_id']
        if not isinstance(operation_name, str) or not 1 <= len(operation_name.strip()) <= 120:
            raise ValueError('Operasyon adı 1–120 karakter olmalıdır.')
        if type(center) is not int or not 0 < center <= 2147483647:
            raise ValueError('Geçerli bir iş merkezi seçin.')
        operation = {'name': operation_name.strip(), 'workcenter_id': center}
        content['operation'] = operation
    fingerprint=hashlib.sha256(json.dumps(content,sort_keys=True,ensure_ascii=False).encode()).hexdigest()
    return {'reference':code,'name':name.strip(),'revision':revision.strip(),'request_id':request_id,'files':checked,'manifest':manifest,'fingerprint':fingerprint,'inventory':inventory,'operation':operation,'operation_workcenter_ids':workcenter_ids}


def validate_assembly_zip(data, code):
    try:
        with zipfile.ZipFile(BytesIO(data)) as archive:
            if not any('/' not in entry.filename and '\\' not in entry.filename
                       and entry.filename.lower().endswith('.sldasm')
                       and matches_file_reference(entry.filename, code) for entry in archive.infolist()):
                raise ValueError('Montaj arşivinde ana SolidWorks montaj dosyası yok.')
    except zipfile.BadZipFile as error:
        raise ValueError('SolidWorks montaj arşivi okunamadı.') from error
