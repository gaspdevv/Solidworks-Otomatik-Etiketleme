from markupsafe import Markup
from odoo import api,fields,models,Command
from odoo.exceptions import AccessError,UserError
from odoo.tools.binary import BinaryBytes
from .validation import DRIVE_FILE_TYPES, reference, validate, validate_tree
import json
import hashlib
import unicodedata

DIMENSION_FIELDS = ('x_pronom_length_mm', 'x_pronom_width_mm', 'x_pronom_height_mm')
TECHNICAL_FILE_TYPES = ('pdf', 'step', 'dxf', 'native', 'edrawings', 'parasolid', 'stl')
VARIANT_MARKER = 'pronom-copilot-technical:'
PUBLICATION_FILE_MIMETYPES = {
    'pdf': 'application/pdf', 'step': 'application/step', 'dxf': 'application/dxf', 'jpg': 'image/jpeg',
}
TREE_REVISION = '__pronom_assembly_tree__'
TREE_FILES_REVISION = '__pronom_assembly_files__'


class StepBinary(BinaryBytes):
    __slots__ = ()

    @property
    def mimetype(self):
        return PUBLICATION_FILE_MIMETYPES['step']

class ProductBinding(models.Model):
    _name='pronom.copilot.product'
    _description='Co-Pilot referans eşleşmesi'
    company_id=fields.Many2one('res.company',required=True,ondelete='restrict')
    reference=fields.Char(required=True)
    product_id=fields.Many2one('product.template',required=True,ondelete='cascade')
    _unique_reference=models.Constraint('UNIQUE(company_id,reference)','Bu referans zaten yayınlanmış. Önizlemeyi yenileyin.')

class Publication(models.Model):
    _name='pronom.copilot.publication'
    _description='Co-Pilot ürün yayını'
    _order='id desc'
    company_id=fields.Many2one('res.company',required=True,ondelete='restrict')
    product_id=fields.Many2one('product.template',required=True,ondelete='cascade')
    request_id=fields.Char(required=True)
    fingerprint=fields.Char(required=True)
    reference=fields.Char(required=True)
    revision=fields.Char()
    manifest=fields.Text(required=True)
    publisher_id=fields.Many2one('res.users',required=True,ondelete='restrict')
    _unique_request=models.Constraint('UNIQUE(company_id,request_id)','Bu yayın işlem kimliği zaten kullanılmış.')

class Product(models.Model):
    _inherit='product.template'


    x_pronom_length_mm = fields.Float()
    x_pronom_width_mm = fields.Float()
    x_pronom_height_mm = fields.Float()
    x_pronom_technical_pdf = fields.Binary(attachment=True)
    x_pronom_technical_pdf_filename = fields.Char()
    x_pronom_technical_step = fields.Binary(attachment=True)
    x_pronom_technical_step_filename = fields.Char()
    x_pronom_technical_dxf = fields.Binary(attachment=True)
    x_pronom_technical_dxf_filename = fields.Char()
    x_pronom_technical_native = fields.Binary(attachment=True)
    x_pronom_technical_native_filename = fields.Char()
    x_pronom_technical_edrawings = fields.Binary(attachment=True)
    x_pronom_technical_edrawings_filename = fields.Char()
    x_pronom_technical_parasolid = fields.Binary(attachment=True)
    x_pronom_technical_parasolid_filename = fields.Char()
    x_pronom_technical_stl = fields.Binary(attachment=True)
    x_pronom_technical_stl_filename = fields.Char()

    x_pronom_copilot_pdf_variants = fields.Html(compute='_compute_pronom_technical_variants')
    x_pronom_copilot_step_variants = fields.Html(compute='_compute_pronom_technical_variants')
    x_pronom_copilot_dxf_variants = fields.Html(compute='_compute_pronom_technical_variants')
    x_pronom_copilot_native_variants = fields.Html(compute='_compute_pronom_technical_variants')
    x_pronom_copilot_edrawings_variants = fields.Html(compute='_compute_pronom_technical_variants')
    x_pronom_copilot_parasolid_variants = fields.Html(compute='_compute_pronom_technical_variants')
    x_pronom_copilot_stl_variants = fields.Html(compute='_compute_pronom_technical_variants')

    def _pronom_technical_attachments(self):
        return self.env['ir.attachment'].search([
            ('res_model', '=', self._name), ('res_id', 'in', self.ids), ('res_field', '=', False),
            ('type', '=', 'binary'),
            ('description', 'in', [VARIANT_MARKER + kind for kind in TECHNICAL_FILE_TYPES]),
        ], order='name, id')

    def _compute_pronom_technical_variants(self):
        by_product = {}
        for attachment in self._pronom_technical_attachments():
            by_product.setdefault((attachment.res_id, attachment.description), []).append(attachment)
        link = Markup('<a class="btn btn-outline-secondary btn-sm text-break" href="/web/content/{}?download=1">{}</a>')
        for product in self:
            for kind in TECHNICAL_FILE_TYPES:
                primary = product['x_pronom_technical_' + kind + '_filename']
                has_primary = bool(primary and product.with_context(bin_size=True)['x_pronom_technical_' + kind])
                variants = by_product.get((product.id, VARIANT_MARKER + kind), [])
                links = [link.format(item.id, item.name) for item in variants
                         if not has_primary or item.name.casefold() != primary.casefold()]
                product['x_pronom_copilot_' + kind + '_variants'] = (
                    Markup('<div class="d-flex flex-wrap gap-2">{}</div>').format(Markup('').join(links))
                    if links else False
                )

    def _pronom_store_technical_variants(self, files):
        variants = [(key.partition(':')[0], file) for key, file in files.items() if ':' in key]
        if not variants:
            return
        product = self.sudo()
        attachments = self.env['ir.attachment'].sudo().with_context(
            image_no_postprocess=True, disable_product_documents_creation=True,
        )
        def attachment_key(kind, name):
            return kind, unicodedata.normalize('NFC', name).casefold()

        existing = {attachment_key(item.description, item.name): item
                    for item in product._pronom_technical_attachments()}
        for kind, file in variants:
            marker = VARIANT_MARKER + kind
            record = existing.get(attachment_key(marker, file['filename']))
            values = {'name': file['filename'], 'raw': file['data'],
                      'mimetype': PUBLICATION_FILE_MIMETYPES.get(kind, 'application/octet-stream')}
            if record:
                if record.checksum != hashlib.sha1(file['data']).hexdigest() or record.name != file['filename']:
                    record.write(values)
            else:
                attachments.create(dict(values, description=marker, res_model=self._name,
                                        res_id=self.id, public=False))
        self.invalidate_recordset(['x_pronom_copilot_' + kind + '_variants' for kind in TECHNICAL_FILE_TYPES])

    @api.model
    def pronom_copilot_publication_status(self, codes):
        """Read-only batch lookup using the same identity rules as publication."""
        self._pronom_publisher_check()
        if not isinstance(codes, list) or len(codes) > 250:
            raise UserError('Bir sorguda en fazla 250 ürün kontrol edilebilir.')
        try:
            codes = list(dict.fromkeys(reference(code) for code in codes))
        except (ValueError, TypeError) as error:
            raise UserError(str(error)) from None
        if not codes:
            return {'references': {}, 'company_id': self.env.company.id}
        bindings = self.env['pronom.copilot.product'].sudo().search([
            ('company_id', '=', self.env.company.id), ('reference', 'in', codes),
        ])
        # Exact case-insensitive comparison; underscores and % are literal.
        patterns = [code.replace('\\', '\\\\').replace('%', '\\%').replace('_', '\\_') for code in codes]
        domain = ['|'] * (len(patterns) - 1) + [('default_code', '=ilike', pattern) for pattern in patterns]
        products = self.sudo().with_context(active_test=False).search([
            ('company_id', 'in', [False, self.env.company.id]), *domain,
        ])
        rows = {}
        for code in codes:
            bound = bindings.filtered(lambda binding: binding.reference == code).with_context(active_test=False).product_id
            matches = products.filtered(lambda product: reference(product.default_code) == code)
            found = bound | matches
            if any(product.company_id and product.company_id != self.env.company for product in found):
                raise UserError('Ürün eşleşmesi başka şirkete ait: ' + code)
            if len(found) > 1:
                raise UserError('Bu referansa ait birden fazla ürün var: ' + code)
            rows[code] = {'exists': bool(found), 'product_id': found.id or False,
                          'archived': bool(found and not found.active)}
        return {'references': rows, 'company_id': self.env.company.id}

    def _pronom_publisher_check(self):
        if not (self.env.user.has_group('base.group_system') or self.env.user.has_group('mrp.group_mrp_manager') or self.env.user.has_group('pronom_copilot.group_copilot_publisher')):
            raise AccessError('Co-Pilot ürün yayınlama yetkiniz yok.')

    @api.model
    def pronom_copilot_manufacturing_status(self, code):
        """Visible active manufacturing orders for one published reference, without writes."""
        lookup = self.pronom_copilot_publication_status([code])
        code = reference(code)
        identity = lookup['references'][code]
        result = {'reference': code, 'exists': identity['exists'], 'orders': [],
                  'total_count': 0, 'company_id': self.env.company.id,
                  'checked_at': fields.Datetime.now().isoformat()}
        if not identity['exists']:
            return result
        # Respect the caller's manufacturing ACLs and record rules, including work-center restrictions.
        production_model = self.env['mrp.production']
        production_model.check_access('read')
        product = self.with_context(active_test=False).browse(identity['product_id'])
        product.check_access('read')
        domain = [('product_id', 'in', product.product_variant_ids.ids),
                  ('company_id', '=', self.env.company.id),
                  ('state', 'in', ['draft', 'confirmed', 'progress', 'to_close'])]
        result['total_count'] = production_model.search_count(domain)
        orders = production_model.search(domain + [('state', '=', 'progress')], order='date_start, id', limit=8)
        if len(orders) < 8:
            orders |= production_model.search(domain + [('state', '!=', 'progress')],
                                              order='date_start, id', limit=8 - len(orders))
        mo_labels = {'draft': 'Taslak', 'confirmed': 'Planlandı', 'progress': 'İşlemde',
                     'to_close': 'Kapatılacak'}
        wo_labels = {'blocked': 'Önceki operasyon bekleniyor', 'ready': 'Başlamadı',
                     'progress': 'İşlemde', 'done': 'Tamamlandı', 'cancel': 'İptal edildi'}
        for production in orders:
            operations = []
            visible_workorders = production.workorder_ids.filtered(
                lambda workorder: workorder.has_access('read')
            ).sorted(lambda workorder: (workorder.sequence, workorder.id))
            for workorder in visible_workorders:
                state = workorder.state
                label = wo_labels.get(state, state)
                if state == 'progress':
                    label = 'Çalışılıyor' if workorder.time_ids.filtered(lambda time: not time.date_end) else 'Duraklatıldı'
                operations.append({'name': workorder.name, 'workcenter': workorder.workcenter_id.name or '',
                                   'state': state, 'state_label': label,
                                   'produced': workorder.qty_produced,
                                   'quantity': workorder.qty_production})
            project = getattr(production, 'project_id', False)
            result['orders'].append({
                'name': production.name, 'state': production.state,
                'state_label': mo_labels.get(production.state, production.state),
                'project': (getattr(project, 'x_pronom_code', False) or project.name) if project else '',
                'customer': getattr(getattr(production, 'x_pronom_customer_id', False), 'display_name', ''),
                'quantity': production.product_qty, 'produced': production.qty_produced,
                'unit': production.uom_id.name, 'operations': operations,
            })
        return result

    def _pronom_matching_product(self,code):
        binding = self.env['pronom.copilot.product'].sudo().search([
            ('company_id', '=', self.env.company.id), ('reference', '=', code),
        ], limit=1)
        product = binding.with_context(active_test=False).product_id
        if product and product.company_id and product.company_id != self.env.company:
            raise UserError('Bu referans başka şirkete taşınmış bir ürüne bağlı. Önce Odoo kaydını kontrol edin.')

        pattern = code.replace('\\', '\\\\').replace('%', '\\%').replace('_', '\\_')
        rows = self.sudo().with_context(active_test=False).search([
            ('default_code', '=ilike', pattern), ('company_id', 'in', [False, self.env.company.id]),
        ])
        if product and rows - product:
            raise UserError('Bu referans daha önce başka bir ürüne bağlanmış. Önce Odoo kayıtlarını kontrol edin.')
        if len(rows) > 1:
            raise UserError('Bu referansa ait birden fazla ürün var. Önce Odoo kayıtlarını kontrol edin.')
        product = product or rows
        if product and not product.active:
            raise UserError('Bu referanstaki ürün arşivlenmiş. Önce Odoo kaydını kontrol edin.')
        if product and len(product.product_variant_ids) != 1:
            raise UserError('Varyantlı ürün bu yayın akışında güncellenemez.')
        return product

    def _pronom_open_orders(self,product):
        return bool(product and self.env['mrp.production'].sudo().search_count([('product_id','in',product.product_variant_ids.ids),('state','in',['confirmed','progress','to_close'])]))

    def _pronom_product_routes(self):
        return self.env['stock.route'].sudo().search([
            ('product_selectable', '=', True), ('company_id', 'in', [False, self.env.company.id]),
        ])

    def _pronom_previous_publication(self, product, *, tree=False):
        return self.env['pronom.copilot.publication'].sudo().search([
            ('company_id', '=', self.env.company.id), ('product_id', '=', product.id),
            *([('revision', '=', TREE_FILES_REVISION)] if tree else [
                '|', ('revision', '=', False), ('revision', 'not in', [TREE_REVISION, TREE_FILES_REVISION]),
            ]),
        ], limit=1) if product else self.env['pronom.copilot.publication']

    @api.model
    def pronom_copilot_preflight(self,code):
        self._pronom_publisher_check()
        try:code=reference(code)
        except ValueError as error:raise UserError(str(error)) from None
        product=self._pronom_matching_product(code)
        mto = self.env.ref('stock.route_warehouse0_mto').sudo()
        categories = self.env['product.category'].search([]).sorted('complete_name')
        publication = self._pronom_previous_publication(product)
        return {'reference':code,'exists':bool(product),'product_id':product.id or False,'name':product.name if product else '',
                'write_date':product.write_date.isoformat() if product else False,
                'open_orders':self._pronom_open_orders(product),'company_id':self.env.company.id,'company':self.env.company.name,
                'inventory_supported': True,
                'assembly_gzip_supported': True,
                'individual_assembly_files_supported': True,
                'technical_file_variants_supported': True,
                'project_tree_supported': True,
                'published_files': json.loads(publication.manifest) if publication else {},
                'dimensions_supported': all(field in self._fields for field in DIMENSION_FIELDS),
                'weight_unit': self._get_weight_uom_name_from_ir_config_parameter(),
                'volume_unit': self._get_volume_uom_name_from_ir_config_parameter(),
                'routes': [{'id': route.id, 'name': route.display_name} for route in self._pronom_product_routes()],
                'route_ids': product.route_ids.ids,
                'category_choices': [{'id': category.id, 'name': category.complete_name} for category in categories],
                'category_id': product.categ_id.id if product else self.default_get(['categ_id']).get('categ_id') or False,
                'mto_available': mto in self._pronom_product_routes(),
                'mto_selected': mto in product.route_ids,
                'ordered_operations_supported': True,
                'workcenters': [{'id': center.id, 'name': center.display_name}
                                for center in self._pronom_workcenters()]}

    def _pronom_workcenters(self):
        return self.env['mrp.workcenter'].sudo().search([
            ('active', '=', True), ('company_id', '=', self.env.company.id),
        ], order='sequence, id')

    def _pronom_manufacturing_bom(self, product):
        company = self.env.company
        boms = self.env['mrp.bom'].sudo().search([
            ('product_tmpl_id', '=', product.id), ('type', '=', 'normal'),
            ('company_id', 'in', [False, company.id]),
            ('product_id', 'in', [False, product.product_variant_id.id]),
        ], limit=2)
        if len(boms) > 1 or (boms and boms.company_id != company):
            raise UserError('Ürün için birden fazla veya ortak üretim reçetesi var. Operasyonu Odoo’dan ekleyin.')
        return boms

    def _pronom_add_operation(self, product, operation):
        company = self.env.company
        center = self._pronom_workcenters().filtered(lambda wc: wc.id == operation['workcenter_id'])
        if not center:
            raise UserError('İş merkezi artık etkin değil veya bu şirkete ait değil.')
        boms = self._pronom_manufacturing_bom(product)
        values = {'name': operation['name'], 'workcenter_id': center.id}
        if not boms:
            self.env['mrp.bom'].sudo().create({
                'product_tmpl_id': product.id, 'product_qty': 1,
                'uom_id': product.uom_id.id, 'company_id': company.id,
                'type': 'normal', 'operation_ids': [Command.create(values)],
            })
        elif not boms.operation_ids.filtered(lambda op: op.active and op.name == values['name'] and op.workcenter_id == center):
            values['sequence'] = max(boms.operation_ids.mapped('sequence'), default=0) + 10
            boms.write({'operation_ids': [Command.create(values)]})

    def _pronom_set_operation_order(self, product, workcenter_ids):
        centers = {center.id: center for center in self._pronom_workcenters()}
        if set(workcenter_ids) - centers.keys():
            raise UserError('Bir iş merkezi artık etkin değil veya bu şirkete ait değil.')
        bom = self._pronom_manufacturing_bom(product)
        if not bom:
            if not workcenter_ids:
                return
            bom = self.env['mrp.bom'].sudo().create({
                'product_tmpl_id': product.id, 'product_qty': 1,
                'uom_id': product.uom_id.id, 'company_id': self.env.company.id, 'type': 'normal',
            })
        remaining = list(bom.operation_ids.sorted(lambda operation: (operation.sequence, operation.id)))
        ordered = []
        for center_id in workcenter_ids:
            center = centers[center_id]
            operation = next((item for item in remaining if
                              item.active and item.workcenter_id.id == center_id and item.name == center.name), None)
            if operation:
                remaining.remove(operation)
            else:
                operation = self.env['mrp.routing.workcenter'].sudo().create({
                    'bom_id': bom.id, 'workcenter_id': center_id, 'name': center.name,
                })
            ordered.append(operation)
        operations = self.env['mrp.routing.workcenter'].sudo()
        # Archived operations remain linked to historical work orders.
        operations.browse([operation.id for operation in remaining]).action_archive()
        if bom.allow_operation_dependencies:
            operations.browse([operation.id for operation in ordered]).write({
                'blocked_by_operation_ids': [Command.clear()],
            })
        for sequence, operation in enumerate(ordered, 1):
            operation.sequence = sequence * 10
        if bom.allow_operation_dependencies:
            for previous, operation in zip(ordered, ordered[1:]):
                operation.blocked_by_operation_ids = [Command.set(previous.ids)]

    def _pronom_update_tree_bom(self, parent, children, notices):
        bom = self._pronom_manufacturing_bom(parent)
        if not bom and not children:
            return
        if not bom:
            bom = self.env['mrp.bom'].sudo().create({
                'product_tmpl_id': parent.id, 'product_qty': 1,
                'uom_id': parent.uom_id.id, 'company_id': self.env.company.id, 'type': 'normal',
            })
        ownership = self.env['ir.config_parameter'].sudo()
        key = f'pronom_copilot.assembly_bom_lines.{bom.id}'
        owned_ids = set(json.loads(ownership.get_str(key, '[]')))
        managed = bom.bom_line_ids.filtered(lambda line: line.id in owned_ids)
        manual = (bom.bom_line_ids - managed).product_id
        new_ids = []
        for variant, qty in children:
            if variant in manual:
                notices.append(f'{parent.default_code} / {variant.default_code}: elle eklenen reçete satırı korundu.')
                continue
            line = managed.filtered(lambda row: row.product_id == variant)[:1]
            vals = {'product_id': variant.id, 'product_qty': qty * bom.uom_id._compute_quantity(
                bom.product_qty, parent.uom_id, round=False), 'uom_id': variant.uom_id.id}
            if line:
                line.write(vals)
            else:
                line = bom.bom_line_ids.create(dict(vals, bom_id=bom.id))
            new_ids.append(line.id)
        (managed - self.env['mrp.bom.line'].sudo().browse(new_ids)).unlink()
        ownership.set_str(key, json.dumps(new_ids))

    @api.model
    def pronom_copilot_publish_tree(self, payload):
        self._pronom_publisher_check()
        try:
            root, order, nodes, request_id = validate_tree(payload)
            fingerprint = hashlib.sha256(json.dumps(payload, sort_keys=True).encode()).hexdigest()
        except (TypeError, ValueError) as error:
            raise UserError(str(error)) from None
        company = self.env.company
        for key in [f'pronom-publish-request:{company.id}:{request_id}', *(
            f'pronom-publish-product:{company.id}:{code}' for code in sorted(nodes)
        )]:
            self.env.cr.execute('SELECT pg_advisory_xact_lock(hashtext(%s))', [key])
        publications = self.env['pronom.copilot.publication'].sudo()
        log = publications.search([('company_id', '=', company.id), ('request_id', '=', request_id)], limit=1)
        if log:
            if log.revision != TREE_REVISION or log.fingerprint != fingerprint:
                raise UserError('Yayın işlem kimliği başka bir montaj için kullanılmış.')
            return json.loads(log.manifest)
        products = {code: self._pronom_matching_product(code) for code in order}
        main = products[root]
        if (main.write_date.isoformat() if main else False) != (payload.get('expected_write_date') or False):
            raise UserError('Ana ürün son kontrolden sonra değişti. Yayın ekranını yeniden açın.')
        open_orders = [code for code in order if nodes[code]['assembly'] and self._pronom_open_orders(products[code])]
        if open_orders:
            raise UserError('Açık üretim emri olan montajların reçetesi değiştirilemez: ' + ', '.join(open_orders))
        root_values = {'name': nodes[root]['name']}
        inventory = payload.get('inventory', {})
        for field in ('weight', 'volume'):
            if field in inventory:
                root_values[field] = inventory[field]
        if 'category_id' in inventory:
            category = self.env['product.category'].search([('id', '=', inventory['category_id'])], limit=1)
            if not category:
                raise UserError('Seçilen kategori artık kullanılamıyor.')
            root_values['categ_id'] = category.id
        if 'mto' in inventory:
            mto = self.env.ref('stock.route_warehouse0_mto').sudo()
            if inventory['mto'] and mto not in self._pronom_product_routes():
                raise UserError('Sipariş Üzerine İkmal rotası bu şirkette etkin değil.')
            root_values['route_ids'] = [Command.link(mto.id) if inventory['mto'] else Command.unlink(mto.id)]
        for code in order:
            if products[code]:
                if code == root:
                    products[code].write(root_values)
            else:
                values = root_values if code == root else {'name': nodes[code]['name']}
                products[code] = self.sudo().create(dict(values, default_code=code, type='consu', company_id=company.id))
        notices = []
        for code in order:
            if nodes[code]['assembly']:
                self._pronom_update_tree_bom(products[code], [
                    (products[child].product_variant_id, qty) for child, qty in nodes[code]['children'].items()
                ], notices)
        centers = {center.id: center for center in self._pronom_workcenters()}
        for center_id in payload.get('operation_workcenter_ids', []):
            if center_id not in centers:
                raise UserError('İş merkezi artık etkin değil veya bu şirkete ait değil.')
            self._pronom_add_operation(products[root], {'name': centers[center_id].name, 'workcenter_id': center_id})
        result = {'product_count': len(products), 'order': order, 'notices': notices, 'published_files': {}}
        for code, product in products.items():
            last = self._pronom_previous_publication(product, tree=True)
            if last:
                manifest = json.loads(last.manifest)
                current = self.env['ir.attachment'].sudo().search([
                    ('res_model', '=', product._name), ('res_id', '=', product.id),
                    ('res_field', 'in', ['image_1920', *[
                        'x_pronom_technical_' + kind for kind in TECHNICAL_FILE_TYPES
                    ]]),
                ])
                result['published_files'][code] = {
                    kind: manifest[kind] for row in current
                    if (kind := ('jpg' if row.res_field == 'image_1920' else
                                 row.res_field.removeprefix('x_pronom_technical_'))) in manifest
                    and row.checksum == manifest[kind].get('field_checksum')
                    and (kind == 'jpg' or
                         product[row.res_field + '_filename'] == manifest[kind]['filename'])
                }
        publications.create({
            'company_id': company.id, 'product_id': products[root].id, 'request_id': request_id,
            'fingerprint': fingerprint, 'reference': root, 'revision': TREE_REVISION,
            'manifest': json.dumps(result, ensure_ascii=False), 'publisher_id': self.env.uid,
        })
        return result

    @api.model
    def pronom_copilot_publish_tree_files(self, payload):
        self._pronom_publisher_check()
        document = payload.get('document') if isinstance(payload, dict) else None
        if document not in ('assembly', 'part'):
            raise UserError('Belge türü geçersiz.')
        try:
            package = validate(payload, tree_document=document)
        except ValueError as error:
            raise UserError(str(error)) from None
        company = self.env.company
        code = package['reference']
        for key in (f'pronom-publish-request:{company.id}:{package["request_id"]}', f'pronom-publish-product:{company.id}:{code}'):
            self.env.cr.execute('SELECT pg_advisory_xact_lock(hashtext(%s))', [key])
        publications = self.env['pronom.copilot.publication'].sudo()
        previous = publications.search([('company_id', '=', company.id), ('request_id', '=', package['request_id'])], limit=1)
        if previous:
            if previous.fingerprint != package['fingerprint']:
                raise UserError('Yayın işlem kimliği farklı dosyalarla kullanılamaz.')
            return {'saved': True}
        product = self._pronom_matching_product(code)
        if not product or self._pronom_open_orders(product):
            raise UserError('Ürün bulunamadı veya açık üretim emrinde kullanılıyor: ' + code)
        files = package['files']
        last = self._pronom_previous_publication(product, tree=True)
        manifest = json.loads(last.manifest) if last else {}
        values = {}
        for kind, file in files.items():
            if ':' in kind:
                continue
            if kind == 'jpg':
                values['image_1920'] = BinaryBytes(file['data'])
            else:
                field = 'x_pronom_technical_' + kind
                values[field] = (StepBinary if kind == 'step' else BinaryBytes)(file['data'])
                values[field + '_filename'] = file['filename']
        product.with_context(tracking_disable=True).write(values)
        product._pronom_store_technical_variants(files)
        manifest.update(package['manifest'])
        for kind in files.keys() - {'jpg'}:
            manifest[kind]['field_checksum'] = hashlib.sha1(files[kind]['data']).hexdigest()
        if 'jpg' in files:
            image = self.env['ir.attachment'].sudo().search([
                ('res_model', '=', product._name), ('res_id', '=', product.id),
                ('res_field', '=', 'image_1920'),
            ], limit=1)
            if image:
                manifest['jpg']['field_checksum'] = image.checksum
        publications.create({
            'company_id': company.id, 'product_id': product.id, 'request_id': package['request_id'],
            'fingerprint': package['fingerprint'], 'reference': code, 'revision': TREE_FILES_REVISION,
            'manifest': json.dumps(manifest, ensure_ascii=False), 'publisher_id': self.env.uid,
        })
        return {'saved': True}

    @api.model
    def pronom_copilot_publish(self,payload):
        self._pronom_publisher_check()
        publication = None
        reused_blobs = {}

        def read_previous_file(code, kind, filename, digest, max_size):
            nonlocal publication
            if publication is None:
                publication = self._pronom_previous_publication(self._pronom_matching_product(code))
            if publication:
                previous = json.loads(publication.manifest).get(kind, {})
                if previous.get('filename') == filename and previous.get('sha256') == digest:
                    attachment = self.env['ir.attachment'].sudo().search([
                        ('res_model', '=', publication._name), ('res_id', '=', publication.id),
                        ('name', '=', filename), ('type', '=', 'binary'), ('file_size', '<=', max_size),
                    ], limit=1)
                    if attachment and attachment.raw:
                        try:
                            with attachment.raw.open() as stream:
                                data = stream.read(max_size + 1)
                            if attachment.store_fname:
                                reused_blobs[kind] = (attachment.store_fname, attachment.checksum)
                            return data
                        except OSError:
                            pass
            raise ValueError('PRONOM_REUSE_UNAVAILABLE')

        try:package=validate(payload, read_previous_file)
        except ValueError as error:raise UserError(str(error)) from None
        code=package['reference'];company=self.env.company
        # All retries serialize by request first, then by product reference.
        for key in [f'pronom-publish-request:{company.id}:{package["request_id"]}',f'pronom-publish-product:{company.id}:{code}']:
            self.env.cr.execute('SELECT pg_advisory_xact_lock(hashtext(%s))',[key])
        publications=self.env['pronom.copilot.publication'].sudo()
        previous=publications.search([('company_id','=',company.id),('request_id','=',package['request_id'])],limit=1)
        if previous:
            if previous.fingerprint!=package['fingerprint']:raise UserError('Aynı işlem kimliği farklı dosyalarla kullanılamaz. Yeni bir yayın başlatın.')
            return {'product_id':previous.product_id.id,'reference':code,'replayed':True,'url':f'/odoo/product.template/{previous.product_id.id}'}
        product=self._pronom_matching_product(code)
        if self._pronom_open_orders(product):raise UserError('Ürün açık üretim emirlerinde kullanılıyor. Üretim devam ederken teknik dosyalar değiştirilemez.')
        expected=payload.get('expected_write_date') or False
        if (product.write_date.isoformat() if product else False)!=expected:
            raise UserError('Ürün son kontrolünüzden sonra değişti. Önizlemeyi yenileyip tekrar yayınlayın.')
        values={'name':package['name']}
        inventory = package['inventory']
        for field in ('weight', 'volume'):
            if field in inventory:
                values[field] = inventory[field]
        if 'dimensions_mm' in inventory:
            if not all(field in self._fields for field in DIMENSION_FIELDS):
                raise UserError('Ebat alanlarını etkinleştirmek için Odoo güncellemesini tamamlayın.')
            values.update(zip(DIMENSION_FIELDS, inventory['dimensions_mm']))
        if 'route_ids' in inventory:
            route_ids = inventory['route_ids']
            available = self._pronom_product_routes()
            if set(route_ids) - set(available.ids):
                raise UserError('Seçilen rota artık bu şirketin ürünleri için kullanılamıyor. Rotaları yeniden yükleyin.')
            preserved = product.route_ids - available
            values['route_ids'] = [Command.set(preserved.ids + route_ids)]
        if 'mto' in inventory:
            mto = self.env.ref('stock.route_warehouse0_mto').sudo()
            if inventory['mto'] and mto not in self._pronom_product_routes():
                raise UserError('Sipariş Üzerine İkmal rotası bu şirkette ürünler için etkin değil.')
            values['route_ids'] = [Command.link(mto.id) if inventory['mto'] else Command.unlink(mto.id)]
        if 'category_id' in inventory:
            category = self.env['product.category'].search([('id', '=', inventory['category_id'])], limit=1)
            if not category:
                raise UserError('Seçilen ürün kategorisi artık kullanılamıyor. Yayın ekranını yeniden açın.')
            values['categ_id'] = category.id
        if 'jpg' in package['files']:
            values['image_1920'] = BinaryBytes(package['files']['jpg']['data'])
        drive_publication = DRIVE_FILE_TYPES <= package['files'].keys()
        attachments = self.env['ir.attachment'].sudo()
        current_blobs = {}
        if product and reused_blobs:
            attachment_fields = ['x_pronom_technical_' + kind for kind in TECHNICAL_FILE_TYPES if kind in reused_blobs]
            if attachment_fields:
                current_blobs = {
                    attachment.res_field: (attachment.store_fname, attachment.checksum)
                    for attachment in attachments.search([
                        ('res_model', '=', product._name), ('res_id', '=', product.id),
                        ('res_field', 'in', attachment_fields), ('type', '=', 'binary'),
                    ])
                }
        for kind in TECHNICAL_FILE_TYPES:
            file = package['files'].get(kind)
            if not file and (kind in ('pdf', 'native', 'edrawings', 'parasolid', 'stl') or drive_publication):
                continue
            field = 'x_pronom_technical_' + kind
            # The snapshot's bytes were validated above. Reuse the product field
            # only when it still points to that same filestore blob.
            if not file or field not in current_blobs or reused_blobs[kind] != current_blobs[field]:
                binary_type = StepBinary if kind == 'step' else BinaryBytes
                values[field] = binary_type(file['data']) if file else False
            values[field + '_filename'] = file['filename'] if file else False
        if product:
            product.with_context(tracking_disable=True).write(values)
        else:
            values.update({'default_code': code, 'type': 'consu', 'company_id': company.id})
            product=self.sudo().with_context(tracking_disable=True).create(values)
        product._pronom_store_technical_variants(package['files'])
        if package['operation_workcenter_ids']:
            self._pronom_set_operation_order(product, package['operation_workcenter_ids'])
        elif package['operation']:
            self._pronom_add_operation(product, package['operation'])
        elif drive_publication:
            self._pronom_set_operation_order(product, [])
        bindings=self.env['pronom.copilot.product'].sudo()
        binding=bindings.search([('company_id','=',company.id),('reference','=',code)],limit=1)
        if binding and binding.product_id!=product:raise UserError('Referans eşleşmesi değişmiş. Yayınlama durduruldu.')
        if not binding:bindings.create({'company_id':company.id,'reference':code,'product_id':product.id})
        publication=publications.create({'company_id':company.id,'product_id':product.id,'request_id':package['request_id'],'fingerprint':package['fingerprint'],'reference':code,'revision':package['revision'],'manifest':json.dumps(package['manifest'],ensure_ascii=False),'publisher_id':self.env.uid})
        # Keep immutable snapshots for traceability; filestore hashes deduplicate data.
        attachments.with_context(image_no_postprocess=True).create([
            {'name': file['filename'], 'raw': file['data'], 'res_model': publication._name,
             'res_id': publication.id, 'public': False,
             'mimetype': PUBLICATION_FILE_MIMETYPES.get(kind.partition(':')[0], 'application/octet-stream')}
            for kind, file in package['files'].items()
        ])
        return {'product_id':product.id,'reference':code,'replayed':False,'url':f'/odoo/product.template/{product.id}'}
