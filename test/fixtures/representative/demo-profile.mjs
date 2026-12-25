// Opt-in "demo" profile for the synthetic three-system fixture.
// It adds people, containers, components, code symbols, external systems, design records and
// richer ontologies on top of the standard fixture, so walkthroughs look closer to real systems.
// The standard profile is unchanged: acceptance and regression suites pin its exact shape.
// Everything here is invented. It is not evidence about any real system.

import { mkdirSync, writeFileSync } from 'node:fs';
import { join, dirname } from 'node:path';
import { execFileSync } from 'node:child_process';
import { Writer, DataFactory } from 'n3';

const { namedNode, literal, quad } = DataFactory;
const K = 'https://ontology-kit.dev/schema#', RDF = 'http://www.w3.org/1999/02/22-rdf-syntax-ns#', RDFS = 'http://www.w3.org/2000/01/rdf-schema#';
const XSD = 'http://www.w3.org/2001/XMLSchema#';
const PERSON = 'https://example.test/person';
const APPLIES_TO = 'https://example.test/architecture#applies-to';

export const DEMO_PROFILE = 'demo';
/** The demo with a node in each source that denotes its own Order, and reviewed links for two of them (feature #478). */
export const LINKED_PROFILE = 'linked';
export const PROFILES = ['standard', DEMO_PROFILE, LINKED_PROFILE];
/** The node that denotes each source's Order in the linked profile. */
export const ORDER_NODES = new Map([['ecommerce', 'component'], ['warehouse', 'order-intake'], ['accounting', 'component']]);
/** The sources whose Order is linked to the shared BusinessOrder in the linked profile. */
export const LINKED_ORDERS = ['ecommerce', 'warehouse'];

// ---------------------------------------------------------------------------------------------
// System specifications. Existing standard nodes keep their IRIs: system, container, component
// and external. Flows are [from, to, sentence, basis?]; basis defaults to direct.
// ---------------------------------------------------------------------------------------------

const ecommerce = {
  name: 'ecommerce',
  readme: 'Ecommerce runs the customer-facing web shop: browsing, basket, checkout, payment and order tracking.',
  people: [
    { id: 'shopper', label: 'Shopper', text: 'A Shopper browses products, fills a basket and pays through the Web storefront.' },
    { id: 'customer-service', label: 'Customer service agent', text: 'A Customer service agent answers order queries and issues refunds from the Customer service console.' }
  ],
  containers: [
    { id: 'web', label: 'Web storefront', text: 'Web storefront: React single-page application served from the CDN.' },
    { id: 'container', label: 'Storefront API', text: 'Storefront API: Node.js REST API behind the API gateway; owns baskets and orders.', existing: true },
    { id: 'checkout', label: 'Checkout service', text: 'Checkout service: Node.js service that runs checkout, payment authorisation and refunds.' },
    { id: 'accounts', label: 'Customer accounts service', text: 'Customer accounts service: profiles, saved addresses and marketing preferences.' },
    { id: 'catalogue', label: 'Product catalogue service', text: 'Product catalogue service: product data, prices and availability badges.' },
    { id: 'orders-db', label: 'Orders database', text: 'Orders database: PostgreSQL 16 cluster holding baskets, orders and payments.' },
    { id: 'search', label: 'Search index', text: 'Search index: OpenSearch index rebuilt from the Product catalogue service.' },
    { id: 'events', label: 'Order event publisher', text: 'Order event publisher: outbox relay that publishes order events to the message bus.' },
    { id: 'back-office', label: 'Customer service console', text: 'Customer service console: internal web app for agents.' }
  ],
  components: [
    { id: 'basket', parent: 'container', label: 'Basket management', text: 'Basket management (Storefront API) adds, removes and prices basket lines.' },
    { id: 'pricing', parent: 'container', label: 'Pricing and promotions', text: 'Pricing and promotions (Storefront API) applies price lists, discounts and promotion codes.' },
    { id: 'component', parent: 'container', label: 'Order processing', text: 'Order processing (Storefront API) creates orders from paid baskets and tracks their status.', existing: true },
    { id: 'checkout-orchestration', parent: 'checkout', label: 'Checkout orchestration', text: 'Checkout orchestration (Checkout service) validates the basket, address and payment in order.' },
    { id: 'payment-auth', parent: 'checkout', label: 'Payment authorisation', text: 'Payment authorisation (Checkout service) authorises and captures card payments.' },
    { id: 'refunds', parent: 'checkout', label: 'Refund handling', text: 'Refund handling (Checkout service) issues full and partial refunds.' },
    { id: 'notifications', parent: 'checkout', label: 'Customer notifications', text: 'Customer notifications (Checkout service) sends order confirmation and dispatch messages.' },
    { id: 'outbox-relay', parent: 'events', label: 'Outbox relay', text: 'Outbox relay (Order event publisher) reads the outbox table and publishes each event to the message bus.' }
  ],
  externals: [
    { id: 'external', label: 'Warehouse fulfilment', existing: true },
    { id: 'accounting-feed', label: 'Accounting ledger', text: 'Accounting ledger: the Accounting system receives payment captured and refund issued events.', bind: 'accounting', integration: 'accounting' },
    { id: 'payment-gateway', label: 'Payment gateway', text: 'Payment gateway: third-party card processor; card data never touches our systems.' },
    { id: 'messaging', label: 'Email and SMS provider', text: 'Email and SMS provider: third-party delivery of customer messages.' },
    { id: 'address-lookup', label: 'Address lookup service', text: 'Address lookup service: third-party postcode and address validation.' },
    { id: 'identity', label: 'Identity provider', text: 'Identity provider: hosted sign-in and multi-factor authentication for shoppers.' }
  ],
  integrations: {
    warehouse: {
      title: 'Warehouse fulfilment integration',
      lines: [
        'Ecommerce hands every paid order to the Warehouse fulfilment system for picking and dispatch.',
        'Transport: OrderPlaced events on the shared message bus, published by the Order event publisher.',
        'Warehouse fulfilment publishes ShipmentDispatched events that Ecommerce uses for tracking messages.'
      ]
    },
    accounting: {
      title: 'Accounting integration',
      lines: [
        'Ecommerce sends PaymentCaptured and RefundIssued events to the Accounting system.',
        'The Accounting system is the owner of the general ledger; Ecommerce never posts journals itself.',
        'Daily payment gateway settlement files go straight from the gateway to Accounting.'
      ]
    }
  },
  flows: [
    ['shopper', 'web', 'The Shopper uses the Web storefront in a browser or on mobile.'],
    ['customer-service', 'back-office', 'Customer service agents use the Customer service console.'],
    ['web', 'container', 'The Web storefront calls the Storefront API over HTTPS/JSON.'],
    ['web', 'identity', 'The Web storefront redirects shoppers to the Identity provider to sign in.'],
    ['back-office', 'container', 'The Customer service console reads orders through the Storefront API.'],
    ['container', 'catalogue', 'The Storefront API reads products and prices from the Product catalogue service.'],
    ['container', 'checkout', 'The Storefront API starts checkout in the Checkout service.'],
    ['container', 'accounts', 'The Storefront API reads delivery addresses from the Customer accounts service.'],
    ['container', 'orders-db', 'The Storefront API reads and writes baskets and orders in the Orders database.'],
    ['container', 'address-lookup', 'Request logs suggest the Storefront API also calls the Address lookup service directly; not confirmed.', 'inferred'],
    ['catalogue', 'search', 'The Product catalogue service rebuilds the Search index on every product change.'],
    ['accounts', 'identity', 'The Customer accounts service trusts tokens issued by the Identity provider.'],
    ['checkout', 'orders-db', 'The Checkout service writes payments to the Orders database.'],
    ['checkout', 'payment-gateway', 'The Checkout service calls the Payment gateway to authorise and capture cards.'],
    ['checkout', 'events', 'The Checkout service writes order events to the outbox read by the Order event publisher.'],
    ['checkout', 'messaging', 'The Checkout service sends customer messages through the Email and SMS provider.'],
    ['events', 'external', 'The Order event publisher sends OrderPlaced events to Warehouse fulfilment.', 'direct', 'warehouse'],
    ['events', 'accounting-feed', 'The Order event publisher sends PaymentCaptured and RefundIssued events to the Accounting ledger.', 'direct', 'accounting'],
    ['basket', 'pricing', 'Basket management asks Pricing and promotions to price every basket change.', 'direct', 'components'],
    ['component', 'outbox-relay', 'Order processing records OrderPlaced in the outbox read by the Outbox relay.', 'direct', 'components'],
    ['outbox-relay', 'external', 'The Outbox relay publishes OrderPlaced for Warehouse fulfilment.', 'direct', 'components'],
    ['outbox-relay', 'accounting-feed', 'The Outbox relay publishes PaymentCaptured and RefundIssued for the Accounting ledger.', 'direct', 'components'],
    ['checkout-orchestration', 'payment-auth', 'Checkout orchestration calls Payment authorisation once the address is valid.', 'direct', 'components'],
    ['checkout-orchestration', 'notifications', 'Checkout orchestration asks Customer notifications to confirm the order.', 'direct', 'components'],
    ['checkout-orchestration', 'component', 'Checkout orchestration hands the paid basket to Order processing.', 'direct', 'components'],
    ['payment-auth', 'payment-gateway', 'Payment authorisation calls the Payment gateway authorise and capture endpoints.', 'direct', 'components'],
    ['refunds', 'payment-gateway', 'Refund handling calls the Payment gateway refund endpoint.', 'direct', 'components'],
    ['refunds', 'accounting-feed', 'Refund handling probably notifies the Accounting ledger directly as well; to be confirmed.', 'inferred', 'components'],
    ['notifications', 'messaging', 'Customer notifications sends email and SMS through the Email and SMS provider.', 'direct', 'components']
  ],
  code: {
    language: 'ts',
    files: [
      { id: 'order-service', parent: 'component', label: 'OrderService', path: 'src/orders/OrderService.ts', body: [
        "import { OrderRepository } from './OrderRepository';",
        "import { OrderPlacedPublisher } from './OrderPlacedPublisher';",
        '',
        'export class OrderService {',
        '  constructor(private readonly orders: OrderRepository, private readonly events: OrderPlacedPublisher) {}',
        '',
        '  async placeOrder(basketId: string, paymentId: string): Promise<string> {',
        '    const order = await this.orders.createFromBasket(basketId, paymentId);',
        "    await this.events.publish({ type: 'OrderPlaced', orderId: order.id, lines: order.lines });",
        '    return order.id;',
        '  }',
        '}'
      ] },
      { id: 'order-repository', parent: 'component', label: 'OrderRepository', path: 'src/orders/OrderRepository.ts', body: [
        "import { Pool } from 'pg';",
        '',
        'export class OrderRepository {',
        '  constructor(private readonly db: Pool) {}',
        '',
        '  async createFromBasket(basketId: string, paymentId: string) {',
        "    const result = await this.db.query('select * from create_order_from_basket($1, $2)', [basketId, paymentId]);",
        '    return result.rows[0];',
        '  }',
        '}'
      ] },
      { id: 'order-placed-publisher', parent: 'component', label: 'OrderPlacedPublisher', path: 'src/orders/OrderPlacedPublisher.ts', body: [
        "import { Outbox } from '../shared/Outbox';",
        '',
        'export class OrderPlacedPublisher {',
        '  constructor(private readonly outbox: Outbox) {}',
        '',
        '  publish(event: { type: string; orderId: string; lines: unknown[] }) {',
        "    return this.outbox.add('orders', event);",
        '  }',
        '}'
      ] },
      { id: 'checkout-controller', parent: 'checkout-orchestration', label: 'CheckoutController', path: 'src/checkout/CheckoutController.ts', body: [
        "import { PaymentAuthoriser } from './PaymentAuthoriser';",
        '',
        'export class CheckoutController {',
        '  constructor(private readonly payments: PaymentAuthoriser) {}',
        '',
        '  async submit(basketId: string, cardToken: string) {',
        '    return this.payments.authorise(basketId, cardToken);',
        '  }',
        '}'
      ] },
      { id: 'payment-authoriser', parent: 'payment-auth', label: 'PaymentAuthoriser', path: 'src/checkout/PaymentAuthoriser.ts', body: [
        "import { GatewayClient } from './GatewayClient';",
        '',
        'export class PaymentAuthoriser {',
        '  constructor(private readonly gateway: GatewayClient) {}',
        '',
        '  async authorise(basketId: string, cardToken: string) {',
        '    return this.gateway.authorise({ reference: basketId, token: cardToken });',
        '  }',
        '}'
      ] },
      { path: 'src/legacy/promotions.js', body: ['// Legacy promotion rules, not yet mapped into the source graph.', 'module.exports = { rules: [] };'] }
    ],
    calls: [
      ['order-service', 'order-repository'],
      ['order-service', 'order-placed-publisher'],
      ['checkout-controller', 'payment-authoriser']
    ]
  },
  unknownCoverage: { selector: 'src/legacy/**', reason: 'Legacy promotions code has not been mapped into the source graph.' },
  decisions: [
    { id: '0001', slug: 'publish-order-events-through-an-outbox', title: 'Publish order events through an outbox', status: 'accepted', appliesTo: 'events',
      context: 'Orders were lost when the message bus was unavailable during checkout.',
      decision: 'Write order events to an outbox table in the same transaction as the order, and relay them from the Order event publisher.',
      consequences: 'Events are delivered at least once; consumers must be idempotent.' },
    { id: '0002', slug: 'check-warehouse-stock-synchronously', title: 'Check warehouse stock synchronously at checkout', status: 'superseded', supersededBy: '0004', appliesTo: 'container',
      context: 'Shoppers could buy items that were out of stock.',
      decision: 'Call the warehouse stock endpoint for every basket line during checkout.',
      consequences: 'Checkout latency depends on the warehouse being available.' },
    { id: '0003', slug: 'tokenise-cards-with-the-payment-gateway', title: 'Tokenise cards with the payment gateway', status: 'accepted', appliesTo: 'checkout',
      context: 'Holding card numbers would put the whole platform in PCI DSS scope.',
      decision: 'Card details are entered in the gateway-hosted fields; we store only the returned token.',
      consequences: 'Refunds and repeat payments need the gateway token, not the card.' },
    { id: '0004', slug: 'cache-warehouse-stock-availability', title: 'Cache warehouse stock availability', status: 'accepted', appliesTo: 'catalogue',
      context: 'Synchronous stock checks made checkout fail whenever the warehouse was slow.',
      decision: 'Read stock availability from the warehouse every five minutes and show it as an availability badge.',
      consequences: 'A small number of orders can still be placed for items that have just sold out.' }
  ],
  behaviours: [
    { id: 'order-confirmation', label: 'Shopper receives an order confirmation within one minute', status: 'current' },
    { id: 'guest-checkout', label: 'Guest checkout without an account', status: 'retired' }
  ],
  concepts: {
    Customer: 'A person or business that buys from the web shop.',
    Product: 'An item offered for sale, identified by its SKU.',
    Basket: 'The products a shopper intends to buy before checkout.',
    Order: 'A confirmed request from a customer to buy the products in a paid basket.',
    OrderLine: 'One product and quantity within an order.',
    Payment: 'A card payment taken from the customer for an order.',
    DeliveryAddress: 'The address an order is delivered to.',
    Refund: 'Money returned to a customer against an earlier payment.',
    Promotion: 'A time-limited offer that changes the price of eligible products.',
    Discount: 'A promotion that reduces the price by a fixed amount or percentage.',
    Price: 'The amount charged for a product in a given currency.',
    TaxRate: 'The sales tax percentage applied to a product.',
    Currency: 'The currency a price or payment is expressed in.',
    CustomerAccount: 'A registered customer identity with saved details and order history.',
    PaymentAuthorisation: 'A card issuer approval to take a payment, before capture.',
    Return: 'A customer request to send back items from a delivered order.',
    OrderStatus: 'The lifecycle stage of an order, from placed to delivered or cancelled.'
  },
  subclasses: [['Discount', 'Promotion']],
  properties: [
    ['placedBy', 'Order', 'Customer'], ['hasLine', 'Order', 'OrderLine'], ['refersTo', 'OrderLine', 'Product'],
    ['deliveredTo', 'Order', 'DeliveryAddress'], ['pays', 'Payment', 'Order'], ['refunds', 'Refund', 'Payment'],
    ['appliesTo', 'Promotion', 'Product'], ['pricedIn', 'Price', 'Currency'], ['authorises', 'PaymentAuthorisation', 'Payment'],
    ['hasStatus', 'Order', 'OrderStatus'], ['returns', 'Return', 'OrderLine'], ['belongsTo', 'CustomerAccount', 'Customer']
  ]
};

const warehouse = {
  name: 'warehouse',
  readme: 'Warehouse fulfilment runs the distribution centre: stock, picking, packing, dispatch and returns.',
  people: [
    { id: 'picker', label: 'Warehouse picker', text: 'A Warehouse picker picks and packs orders using the Picker handheld app.' },
    { id: 'supervisor', label: 'Shift supervisor', text: 'A Shift supervisor plans pick waves and handles exceptions in the Warehouse management console.' }
  ],
  containers: [
    { id: 'container', label: 'Warehouse service', text: 'Warehouse service: .NET 8 service that owns fulfilment orders, picking, packing and dispatch.', existing: true },
    { id: 'inventory', label: 'Inventory service', text: 'Inventory service: .NET 8 service that owns stock levels, locations and replenishment.' },
    { id: 'handheld', label: 'Picker handheld app', text: 'Picker handheld app: Android app on rugged scanners.' },
    { id: 'wms-console', label: 'Warehouse management console', text: 'Warehouse management console: internal web app for supervisors.' },
    { id: 'order-consumer', label: 'Order event consumer', text: 'Order event consumer: reads OrderPlaced events from the message bus.' },
    { id: 'carrier-adapter', label: 'Carrier integration adapter', text: 'Carrier integration adapter: books collections and fetches tracking numbers.' },
    { id: 'labels', label: 'Label printing service', text: 'Label printing service: renders shipping labels for the packing benches.' },
    { id: 'inventory-db', label: 'Inventory database', text: 'Inventory database: SQL Server database for stock and fulfilment orders.' }
  ],
  components: [
    { id: 'order-intake', parent: 'container', label: 'Order intake', text: 'Order intake (Warehouse service) turns incoming orders into fulfilment orders.' },
    { id: 'component', parent: 'container', label: 'Fulfilment processing', text: 'Fulfilment processing (Warehouse service) drives each fulfilment order from allocation to dispatch.', existing: true },
    { id: 'allocation', parent: 'container', label: 'Stock allocation', text: 'Stock allocation (Warehouse service) reserves stock for each order line.' },
    { id: 'wave-planning', parent: 'container', label: 'Pick wave planning', text: 'Pick wave planning (Warehouse service) groups picks into waves by zone and carrier cut-off.' },
    { id: 'packing', parent: 'container', label: 'Packing', text: 'Packing (Warehouse service) records packages, weights and dimensions.' },
    { id: 'dispatch', parent: 'container', label: 'Dispatch and manifesting', text: 'Dispatch and manifesting (Warehouse service) closes carrier manifests and confirms shipments.' },
    { id: 'returns', parent: 'container', label: 'Returns receiving', text: 'Returns receiving (Warehouse service) inspects returned items and restocks them.' },
    { id: 'availability-api', parent: 'inventory', label: 'Stock availability API', text: 'Stock availability API (Inventory service) publishes available-to-sell quantities.' },
    { id: 'replenishment', parent: 'inventory', label: 'Replenishment', text: 'Replenishment (Inventory service) moves stock from reserve to pick locations.' },
    { id: 'reservations', parent: 'inventory', label: 'Stock reservations', text: 'Stock reservations (Inventory service) holds stock reserved for open fulfilment orders.' },
    { id: 'carrier-booking', parent: 'carrier-adapter', label: 'Carrier booking', text: 'Carrier booking (Carrier integration adapter) books collections and closes manifests with each carrier.' }
  ],
  externals: [
    { id: 'external', label: 'Accounting', existing: true },
    { id: 'storefront', label: 'Ecommerce storefront', text: 'Ecommerce storefront: the Ecommerce system receives shipment and tracking updates and reads stock availability.', bind: 'ecommerce', integration: 'ecommerce' },
    { id: 'carrier', label: 'Parcel carrier', text: 'Parcel carrier: third-party carrier APIs for collection booking and tracking.' },
    { id: 'supplier', label: 'Supplier', text: 'Supplier: suppliers send advance shipping notices before deliveries.' }
  ],
  integrations: {
    ecommerce: {
      title: 'Ecommerce integration',
      lines: [
        'Warehouse fulfilment sends ShipmentDispatched events with tracking numbers to the Ecommerce system.',
        'The Ecommerce system reads stock availability from the Stock availability API every five minutes.',
        'Warehouse fulfilment receives OrderPlaced events from Ecommerce through the Order event consumer.'
      ]
    },
    accounting: {
      title: 'Accounting integration',
      lines: [
        'Warehouse fulfilment sends ShipmentCompleted to Accounting so that sales invoices can be raised.',
        'Goods receipts are sent to Accounting for three-way matching against purchase invoices.'
      ]
    }
  },
  flows: [
    ['picker', 'handheld', 'Warehouse pickers use the Picker handheld app on the warehouse floor.'],
    ['supervisor', 'wms-console', 'Shift supervisors use the Warehouse management console.'],
    ['handheld', 'container', 'The Picker handheld app calls the Warehouse service over the site network.'],
    ['wms-console', 'container', 'The Warehouse management console calls the Warehouse service.'],
    ['order-consumer', 'container', 'The Order event consumer passes each OrderPlaced event to the Warehouse service.'],
    ['container', 'inventory', 'The Warehouse service reserves and releases stock through the Inventory service.'],
    ['container', 'inventory-db', 'The Warehouse service stores fulfilment orders in the Inventory database.'],
    ['container', 'carrier-adapter', 'The Warehouse service books collections through the Carrier integration adapter.'],
    ['inventory', 'inventory-db', 'The Inventory service stores stock levels in the Inventory database.'],
    ['carrier-adapter', 'carrier', 'The Carrier integration adapter calls the Parcel carrier APIs.'],
    ['carrier-adapter', 'labels', 'The Carrier integration adapter sends label data to the Label printing service.'],
    ['supplier', 'inventory', 'Suppliers send advance shipping notices to the Inventory service.'],
    ['container', 'external', 'The Warehouse service sends ShipmentCompleted and goods receipts to Accounting.', 'direct', 'accounting'],
    ['container', 'storefront', 'The Warehouse service sends ShipmentDispatched with tracking numbers to the Ecommerce storefront.', 'direct', 'ecommerce'],
    ['order-intake', 'component', 'Order intake hands each new fulfilment order to Fulfilment processing.', 'direct', 'components'],
    ['component', 'allocation', 'Fulfilment processing asks Stock allocation to reserve stock.', 'direct', 'components'],
    ['component', 'wave-planning', 'Fulfilment processing releases allocated orders to Pick wave planning.', 'direct', 'components'],
    ['allocation', 'reservations', 'Stock allocation reserves stock through Stock reservations.', 'direct', 'components'],
    ['wave-planning', 'packing', 'Pick wave planning sends completed picks to Packing.', 'direct', 'components'],
    ['packing', 'dispatch', 'Packing hands sealed packages to Dispatch and manifesting.', 'direct', 'components'],
    ['dispatch', 'carrier-booking', 'Dispatch and manifesting closes manifests through Carrier booking.', 'direct', 'components'],
    ['carrier-booking', 'carrier', 'Carrier booking calls the Parcel carrier collection and manifest APIs.', 'direct', 'components'],
    ['dispatch', 'external', 'Dispatch and manifesting sends ShipmentCompleted to Accounting.', 'direct', 'components'],
    ['dispatch', 'storefront', 'Dispatch and manifesting sends tracking numbers to the Ecommerce storefront.', 'direct', 'components'],
    ['returns', 'replenishment', 'Returns receiving sends restockable items to Replenishment.', 'direct', 'components'],
    ['returns', 'external', 'Returns receiving probably also notifies Accounting so that credit notes can be raised; not confirmed.', 'inferred', 'components'],
    ['availability-api', 'storefront', 'The Stock availability API serves available-to-sell quantities to the Ecommerce storefront.', 'direct', 'components'],
    ['replenishment', 'reservations', 'Replenishment releases reservations when pick faces are refilled.', 'direct', 'components']
  ],
  code: {
    language: 'cs',
    files: [
      { id: 'fulfilment-order-handler', parent: 'component', label: 'FulfilmentOrderHandler', path: 'src/Warehouse.Service/Fulfilment/FulfilmentOrderHandler.cs', body: [
        'namespace Warehouse.Service.Fulfilment;',
        '',
        'public sealed class FulfilmentOrderHandler(AllocationPolicy allocation, IWaveQueue waves)',
        '{',
        '    public async Task HandleAsync(FulfilmentOrder order, CancellationToken token)',
        '    {',
        '        var reserved = await allocation.ReserveAsync(order, token);',
        '        if (reserved) await waves.EnqueueAsync(order.Id, token);',
        '    }',
        '}'
      ] },
      { id: 'allocation-policy', parent: 'component', label: 'AllocationPolicy', path: 'src/Warehouse.Service/Fulfilment/AllocationPolicy.cs', body: [
        'namespace Warehouse.Service.Fulfilment;',
        '',
        'public sealed class AllocationPolicy(IInventoryClient inventory)',
        '{',
        '    public Task<bool> ReserveAsync(FulfilmentOrder order, CancellationToken token) =>',
        '        inventory.ReserveAsync(order.Lines, preferPickFace: true, token);',
        '}'
      ] },
      { id: 'shipment-dispatcher', parent: 'dispatch', label: 'ShipmentDispatcher', path: 'src/Warehouse.Service/Dispatch/ShipmentDispatcher.cs', body: [
        'namespace Warehouse.Service.Dispatch;',
        '',
        'public sealed class ShipmentDispatcher(ManifestBuilder manifests, IEventBus bus)',
        '{',
        '    public async Task DispatchAsync(Shipment shipment, CancellationToken token)',
        '    {',
        '        await manifests.AddAsync(shipment, token);',
        '        await bus.PublishAsync(new ShipmentDispatched(shipment.OrderId, shipment.TrackingNumber), token);',
        '    }',
        '}'
      ] },
      { id: 'manifest-builder', parent: 'dispatch', label: 'ManifestBuilder', path: 'src/Warehouse.Service/Dispatch/ManifestBuilder.cs', body: [
        'namespace Warehouse.Service.Dispatch;',
        '',
        'public sealed class ManifestBuilder(ICarrierAdapter carriers)',
        '{',
        '    public Task AddAsync(Shipment shipment, CancellationToken token) =>',
        '        carriers.AddToManifestAsync(shipment.Carrier, shipment.TrackingNumber, token);',
        '}'
      ] },
      { path: 'scripts/rebuild-pick-faces.ps1', body: ['# Operational script, not reviewed for the source graph.', "Write-Output 'Rebuilding pick faces'"] }
    ],
    calls: [
      ['fulfilment-order-handler', 'allocation-policy'],
      ['shipment-dispatcher', 'manifest-builder']
    ]
  },
  unknownCoverage: { selector: 'scripts/**', reason: 'Operational scripts have not been reviewed for the source graph.' },
  decisions: [
    { id: '0001', slug: 'allocate-stock-at-order-intake', title: 'Allocate stock at order intake', status: 'accepted', appliesTo: 'container',
      context: 'Stock was double-sold when allocation waited for wave release.',
      decision: 'Reserve stock as soon as a fulfilment order is created.',
      consequences: 'Cancelled orders must release their reservations promptly.' },
    { id: '0002', slug: 'release-pick-waves-every-fifteen-minutes', title: 'Release pick waves every fifteen minutes', status: 'accepted', appliesTo: 'container',
      context: 'Pickers walked the same aisles repeatedly for single orders.',
      decision: 'Batch picks into waves by zone and carrier cut-off every fifteen minutes.',
      consequences: 'An order can wait up to fifteen minutes before picking starts.' },
    { id: '0003', slug: 'integrate-carriers-through-one-adapter', title: 'Integrate carriers through one adapter', status: 'accepted', appliesTo: 'carrier-adapter',
      context: 'Each carrier API was called from several places.',
      decision: 'All carrier calls go through the Carrier integration adapter.',
      consequences: 'Adding a carrier touches one service.' },
    { id: '0004', slug: 'print-labels-on-handhelds', title: 'Print labels on handhelds', status: 'deprecated', appliesTo: 'handheld',
      context: 'Packing benches had no fixed printers.',
      decision: 'Print shipping labels from belt printers paired with handhelds.',
      consequences: 'Deprecated now that every bench uses the Label printing service.' }
  ],
  behaviours: [
    { id: 'dispatch-confirmation', label: 'Shipment confirmation reaches the storefront within five minutes', status: 'current' },
    { id: 'monthly-stock-count', label: 'Full stock count every month', status: 'retired' }
  ],
  concepts: {
    Order: 'A customer order received from the storefront, as seen by the warehouse.',
    FulfilmentOrder: 'The warehouse work order created to pick, pack and ship one customer order.',
    InventoryItem: 'A quantity of one SKU held in the warehouse.',
    StockLocation: 'A place in the warehouse where stock is stored.',
    Pick: 'Taking a quantity of an item from a location for a fulfilment order.',
    Package: 'A sealed parcel ready for a carrier.',
    Shipment: 'One or more packages handed to a carrier for one order.',
    Carrier: 'A delivery company that collects and delivers shipments.',
    PurchaseOrder: 'A warehouse request to a supplier for replenishment stock.',
    GoodsReceipt: 'A record of stock physically received from a supplier.',
    Return: 'Items sent back by a customer and received at the warehouse.',
    StockAdjustment: 'A correction to recorded stock after a count, damage or loss.',
    Bin: 'The smallest addressable stock location, such as a shelf slot.',
    Zone: 'An area of the warehouse with its own pick path.',
    Wave: 'A batch of picks released together.',
    Manifest: 'The list of shipments handed to a carrier at collection.',
    TrackingNumber: 'The carrier reference for following a shipment.',
    CycleCount: 'A scheduled count of a subset of stock locations.',
    Supplier: 'A company that delivers stock to the warehouse.'
  },
  subclasses: [['Bin', 'StockLocation']],
  properties: [
    ['fulfils', 'FulfilmentOrder', 'Order'], ['storedAt', 'InventoryItem', 'StockLocation'], ['locatedIn', 'Bin', 'Zone'],
    ['picks', 'Pick', 'InventoryItem'], ['packedInto', 'Pick', 'Package'], ['shippedIn', 'Package', 'Shipment'],
    ['carriedBy', 'Shipment', 'Carrier'], ['trackedBy', 'Shipment', 'TrackingNumber'], ['receivedAgainst', 'GoodsReceipt', 'PurchaseOrder'],
    ['orderedFrom', 'PurchaseOrder', 'Supplier'], ['groups', 'Wave', 'Pick'], ['lists', 'Manifest', 'Shipment'],
    ['adjusts', 'StockAdjustment', 'InventoryItem'], ['counts', 'CycleCount', 'StockLocation'], ['returnedFrom', 'Return', 'Shipment']
  ]
};

const accounting = {
  name: 'accounting',
  readme: 'Accounting keeps the books: sales and purchase ledgers, the general ledger, VAT and period close.',
  people: [
    { id: 'finance-clerk', label: 'Finance clerk', text: 'A Finance clerk raises credit notes and matches receipts in the Finance portal.' },
    { id: 'controller', label: 'Financial controller', text: 'A Financial controller reviews month-end results in Finance reporting.' }
  ],
  containers: [
    { id: 'container', label: 'Accounting service', text: 'Accounting service: Python service that receives integration feeds and posts to the ledgers.', existing: true },
    { id: 'receivables', label: 'Accounts receivable', text: 'Accounts receivable: sales invoices, receipts and credit notes.' },
    { id: 'payables', label: 'Accounts payable', text: 'Accounts payable: purchase invoices, matching and payment runs.' },
    { id: 'ledger', label: 'General ledger', text: 'General ledger: chart of accounts, journals and VAT.' },
    { id: 'reporting', label: 'Finance reporting', text: 'Finance reporting: management accounts and dashboards.' },
    { id: 'close-batch', label: 'Period-close batch', text: 'Period-close batch: nightly job that accrues, revalues and locks periods.' },
    { id: 'finance-portal', label: 'Finance portal', text: 'Finance portal: internal web app for the finance team.' },
    { id: 'accounting-db', label: 'Accounting database', text: 'Accounting database: PostgreSQL database for all ledgers.' }
  ],
  components: [
    { id: 'feed-intake', parent: 'container', label: 'Integration feed intake', text: 'Integration feed intake (Accounting service) validates events from Ecommerce and Warehouse fulfilment.' },
    { id: 'component', parent: 'container', label: 'Sales and purchase ledgers', text: 'Sales and purchase ledgers (Accounting service) posts sales and purchase transactions.', existing: true },
    { id: 'sales-invoicing', parent: 'receivables', label: 'Sales invoicing', text: 'Sales invoicing (Accounts receivable) raises invoices for shipped orders.' },
    { id: 'cash-allocation', parent: 'receivables', label: 'Cash allocation', text: 'Cash allocation (Accounts receivable) matches receipts to open invoices.' },
    { id: 'credit-notes', parent: 'receivables', label: 'Credit notes', text: 'Credit notes (Accounts receivable) raises credits for refunds and returns.' },
    { id: 'three-way-match', parent: 'payables', label: 'Three-way match', text: 'Three-way match (Accounts payable) matches purchase orders, goods receipts and invoices.' },
    { id: 'payment-runs', parent: 'payables', label: 'Payment runs', text: 'Payment runs (Accounts payable) pays approved supplier invoices twice a week.' },
    { id: 'vat', parent: 'ledger', label: 'VAT reporting', text: 'VAT reporting (General ledger) prepares and submits VAT returns.' },
    { id: 'revenue', parent: 'ledger', label: 'Revenue recognition', text: 'Revenue recognition (General ledger) recognises revenue on dispatch.' },
    { id: 'month-end', parent: 'ledger', label: 'Month-end close', text: 'Month-end close (General ledger) runs the close checklist.' }
  ],
  externals: [
    { id: 'external', label: 'External bank', existing: true },
    { id: 'tax-authority', label: 'Tax authority', text: 'Tax authority: VAT returns are submitted through the tax authority API.' },
    { id: 'settlement', label: 'Payment gateway settlement files', text: 'Payment gateway settlement files: daily settlement reports from the card processor.' },
    { id: 'warehouse-valuation', label: 'Warehouse stock valuation feed', text: 'Warehouse stock valuation feed: month-end stock values supplied by the warehouse team.' }
  ],
  integrations: {
    bank: {
      title: 'Bank integration',
      lines: [
        'Payment runs send payment instruction files to the External bank.',
        'Bank statements are downloaded each morning for cash allocation.'
      ]
    },
    warehouse: {
      title: 'Warehouse stock valuation',
      lines: [
        'Month-end stock valuation arrives as a spreadsheet from the warehouse team.',
        'No reviewed binding to the Warehouse fulfilment source exists yet.'
      ]
    }
  },
  flows: [
    ['finance-clerk', 'finance-portal', 'Finance clerks use the Finance portal.'],
    ['controller', 'reporting', 'Financial controllers use Finance reporting.'],
    ['finance-portal', 'container', 'The Finance portal calls the Accounting service.'],
    ['container', 'receivables', 'The Accounting service posts sales transactions to Accounts receivable.'],
    ['container', 'payables', 'The Accounting service posts purchase transactions to Accounts payable.'],
    ['receivables', 'ledger', 'Accounts receivable posts journals to the General ledger.'],
    ['payables', 'ledger', 'Accounts payable posts journals to the General ledger.'],
    ['ledger', 'accounting-db', 'The General ledger stores journals in the Accounting database.'],
    ['reporting', 'ledger', 'Finance reporting reads balances from the General ledger.'],
    ['close-batch', 'ledger', 'The Period-close batch posts accruals to the General ledger and locks the period.'],
    ['ledger', 'tax-authority', 'The General ledger submits VAT returns to the Tax authority.'],
    ['settlement', 'receivables', 'Payment gateway settlement files are loaded into Accounts receivable.'],
    ['ledger', 'warehouse-valuation', 'The General ledger takes month-end stock values from the Warehouse stock valuation feed.', 'direct', 'warehouse'],
    ['payables', 'external', 'Accounts payable sends payment instructions to the External bank.', 'direct', 'bank'],
    ['feed-intake', 'component', 'Integration feed intake passes validated events to Sales and purchase ledgers.', 'direct', 'components'],
    ['component', 'sales-invoicing', 'Sales and purchase ledgers asks Sales invoicing to invoice each completed shipment.', 'direct', 'components'],
    ['component', 'credit-notes', 'Sales and purchase ledgers asks Credit notes to credit each refund.', 'direct', 'components'],
    ['component', 'three-way-match', 'Sales and purchase ledgers sends goods receipts to Three-way match.', 'direct', 'components'],
    ['sales-invoicing', 'cash-allocation', 'Sales invoicing opens invoices for Cash allocation.', 'direct', 'components'],
    ['credit-notes', 'sales-invoicing', 'Credit notes reference the original sales invoice.', 'direct', 'components'],
    ['three-way-match', 'payment-runs', 'Three-way match approves matched invoices for Payment runs.', 'direct', 'components'],
    ['payment-runs', 'external', 'Payment runs send payment files to the External bank.', 'direct', 'components'],
    ['vat', 'tax-authority', 'VAT reporting submits returns to the Tax authority.', 'direct', 'components'],
    ['month-end', 'revenue', 'Month-end close appears to trigger Revenue recognition; the trigger is undocumented.', 'inferred', 'components']
  ],
  code: {
    language: 'py',
    files: [
      { id: 'ledger-posting', parent: 'component', label: 'LedgerPosting', path: 'src/accounting/ledgers/posting.py', body: [
        'from accounting.ledgers.journal import JournalBuilder',
        '',
        '',
        'class LedgerPosting:',
        '    def __init__(self, journals: JournalBuilder):',
        '        self.journals = journals',
        '',
        '    def post_shipment(self, event):',
        '        journal = self.journals.sales(event.order_id, event.net, event.vat)',
        '        return journal.post()'
      ] },
      { id: 'journal-builder', parent: 'component', label: 'JournalBuilder', path: 'src/accounting/ledgers/journal.py', body: [
        'class JournalBuilder:',
        '    def sales(self, order_id, net, vat):',
        '        return Journal([',
        "            Line('1100-debtors', debit=net + vat),",
        "            Line('4000-sales', credit=net),",
        "            Line('2200-vat-output', credit=vat),",
        '        ], reference=order_id)'
      ] },
      { id: 'invoice-generator', parent: 'sales-invoicing', label: 'InvoiceGenerator', path: 'src/accounting/receivables/invoicing.py', body: [
        'class InvoiceGenerator:',
        '    def for_shipment(self, shipment):',
        '        return SalesInvoice(order_id=shipment.order_id, lines=shipment.lines, due_days=30)'
      ] },
      { id: 'payment-run-scheduler', parent: 'payment-runs', label: 'PaymentRunScheduler', path: 'src/accounting/payables/payment_runs.py', body: [
        'class PaymentRunScheduler:',
        "    RUN_DAYS = ('Tuesday', 'Friday')",
        '',
        '    def due(self, today):',
        '        return today.strftime("%A") in self.RUN_DAYS'
      ] },
      { path: 'src/accounting/legacy_vat/export.py', body: ['# Legacy VAT export, not yet mapped into the source graph.', 'def export():', '    raise NotImplementedError'] }
    ],
    calls: [
      ['ledger-posting', 'journal-builder']
    ]
  },
  unknownCoverage: { selector: 'src/accounting/legacy_vat/**', reason: 'The legacy VAT export has not been mapped into the source graph.' },
  decisions: [
    { id: '0001', slug: 'post-through-one-intake-service', title: 'Post through one intake service', status: 'accepted', appliesTo: 'container',
      context: 'Ecommerce and Warehouse fulfilment wrote journals in different formats.',
      decision: 'All external events enter through Integration feed intake and are posted by the Accounting service.',
      consequences: 'Upstream systems never post journals directly.' },
    { id: '0002', slug: 'submit-vat-returns-through-the-api', title: 'Submit VAT returns through the tax authority API', status: 'accepted', appliesTo: 'ledger',
      context: 'Paper VAT returns are no longer accepted.',
      decision: 'VAT reporting submits returns through the tax authority API.',
      consequences: 'VAT reporting needs stored API credentials and an audit trail.' },
    { id: '0003', slug: 'close-periods-with-a-nightly-batch', title: 'Close periods with a nightly batch', status: 'superseded', supersededBy: '0004', appliesTo: 'close-batch',
      context: 'Period close was a manual checklist.',
      decision: 'Run accruals and period locks in the Period-close batch every night.',
      consequences: 'Late adjustments need a period reopen.' },
    { id: '0004', slug: 'close-periods-on-demand', title: 'Close periods on demand from the Finance portal', status: 'proposed', appliesTo: 'finance-portal',
      context: 'Nightly close locked periods before late invoices arrived.',
      decision: 'Let the Financial controller close a period from the Finance portal.',
      consequences: 'Close timing becomes a finance decision, not a schedule.' }
  ],
  behaviours: [
    { id: 'invoice-after-shipment', label: 'Sales invoice raised within one working day of shipment', status: 'current' },
    { id: 'paper-remittance', label: 'Paper remittance advice for supplier payments', status: 'retired' }
  ],
  concepts: {
    Order: 'A customer order as the basis for revenue and invoicing.',
    SalesInvoice: 'A request for payment sent to a customer.',
    Receipt: 'Money received from a customer.',
    PurchaseInvoice: 'A supplier request for payment.',
    Supplier: 'A company the business buys goods or services from.',
    Payment: 'Money paid out to a supplier.',
    LedgerAccount: 'An account in the chart of accounts.',
    JournalEntry: 'A balanced set of debits and credits posted to the ledger.',
    GeneralLedger: 'The complete set of ledger accounts for the business.',
    CreditNote: 'A document that reduces the amount a customer owes.',
    TaxCode: 'The VAT treatment of a transaction line.',
    VATReturn: 'A periodic VAT submission to the tax authority.',
    AccountingPeriod: 'A month or year that transactions are reported in.',
    CostCentre: 'A part of the business that costs are charged to.',
    BankStatementLine: 'One transaction on a bank statement.',
    PaymentRun: 'A batch of supplier payments sent to the bank together.',
    Debtor: 'A customer who owes the business money.',
    Creditor: 'A supplier the business owes money to.'
  },
  subclasses: [['Creditor', 'Supplier']],
  properties: [
    ['invoices', 'SalesInvoice', 'Order'], ['settles', 'Receipt', 'SalesInvoice'], ['billedBy', 'PurchaseInvoice', 'Supplier'],
    ['pays', 'Payment', 'PurchaseInvoice'], ['postsTo', 'JournalEntry', 'LedgerAccount'], ['partOf', 'LedgerAccount', 'GeneralLedger'],
    ['credits', 'CreditNote', 'SalesInvoice'], ['taxedAt', 'SalesInvoice', 'TaxCode'], ['covers', 'VATReturn', 'AccountingPeriod'],
    ['chargedTo', 'JournalEntry', 'CostCentre'], ['matches', 'BankStatementLine', 'Receipt'], ['includes', 'PaymentRun', 'Payment'],
    ['owedBy', 'SalesInvoice', 'Debtor'], ['owedTo', 'PurchaseInvoice', 'Creditor']
  ]
};

export const demoSystems = new Map([ecommerce, warehouse, accounting].map(s => [s.name, s]));

// ---------------------------------------------------------------------------------------------
// Writers
// ---------------------------------------------------------------------------------------------

function put(root, file, data) { const target = join(root, file); mkdirSync(dirname(target), { recursive: true }); writeFileSync(target, data); }
function blobOf(root, path) { return execFileSync('git', ['hash-object', path], { cwd: root, encoding: 'utf8' }).trim(); }
const escape = text => text.replace(/\\/g, '\\\\').replace(/"/g, '\\"');

export function demoOntology(spec, namespace) {
  const lines = [
    `@prefix : <${namespace}> .`,
    '@prefix owl: <http://www.w3.org/2002/07/owl#> .',
    '@prefix rdfs: <http://www.w3.org/2000/01/rdf-schema#> .',
    '',
    '# Synthetic ontology for the division ontology demo. Invented, not evidence about a real system.',
    ''
  ];
  const parents = new Map(spec.subclasses.map(([child, parent]) => [child, parent]));
  for (const [name, comment] of Object.entries(spec.concepts)) {
    const parent = parents.has(name) ? `; rdfs:subClassOf :${parents.get(name)}` : '';
    lines.push(`:${name} a owl:Class; rdfs:label "${name}"; rdfs:comment "${escape(comment)}"${parent} .`);
  }
  lines.push('');
  for (const [name, domain, range] of spec.properties) {
    lines.push(`:${name} a owl:ObjectProperty; rdfs:label "${name}"; rdfs:domain :${domain}; rdfs:range :${range} .`);
  }
  return lines.join('\n') + '\n';
}

// A document whose lines can be cited individually as graph evidence.
class Doc {
  constructor(path, heading) { this.path = path; this.lines = [`# ${heading}`, '']; }
  line(text) { this.lines.push(text); return this.lines.length; }
  blank() { this.lines.push(''); }
  get text() { return this.lines.join('\n') + '\n'; }
}

/**
 * Writes the demo documents and source code into a source checkout, and returns the extra graph
 * Turtle, C4 mappings and bindings. Call after the standard files are written and before commit.
 */
export function writeDemoSource(root, spec, { id, base }) {
  const docs = new Map();
  const doc = (path, heading) => { if (!docs.has(path)) docs.set(path, new Doc(path, heading)); return docs.get(path); };
  const title = { ecommerce: 'Ecommerce', warehouse: 'Warehouse fulfilment', accounting: 'Accounting' }[spec.name];
  const context = doc('docs/architecture/context.md', `${title} system context`);
  const containers = doc('docs/architecture/containers.md', `${title} containers`);
  const components = doc('docs/architecture/components.md', `${title} components`);
  const integration = name => doc(`docs/integrations/${name}.md`, spec.integrations[name]?.title ?? `${name} integration`);

  // Citable statements: key -> { path, line }
  const cite = new Map();
  context.line('Invented architecture for the division ontology demo; it is not evidence about a real system.'); context.blank();
  context.line('## People'); context.blank();
  for (const p of spec.people) cite.set('node:' + p.id, { doc: context, line: context.line(`- ${p.text}`) });
  context.blank(); context.line('## External systems'); context.blank();
  for (const e of spec.externals.filter(e => !e.existing)) cite.set('node:' + e.id, { doc: context, line: context.line(`- ${e.text}`) });
  containers.line('## Containers'); containers.blank();
  for (const c of spec.containers) cite.set('node:' + c.id, { doc: containers, line: containers.line(`- ${c.text}`) });
  containers.blank(); containers.line('## How containers communicate'); containers.blank();
  components.line('## Components'); components.blank();
  for (const c of spec.components) cite.set('node:' + c.id, { doc: components, line: components.line(`- ${c.text}`) });
  components.blank(); components.line('## How components communicate'); components.blank();
  for (const [name, integ] of Object.entries(spec.integrations)) {
    const d = integration(name);
    integ.lineNumbers = integ.lines.map(text => d.line(text));
    d.blank(); d.line('## Flows'); d.blank();
  }
  const flowCites = spec.flows.map(([from, to, sentence, basis = 'direct', where = 'containers']) => {
    const d = where === 'containers' ? containers : where === 'components' ? components : integration(where);
    return { from, to, basis, doc: d, line: d.line(`- ${sentence}`) };
  });

  // ADRs and behaviours
  const adrPaths = new Map();
  for (const adr of spec.decisions) {
    const path = `docs/adr/${adr.id}-${adr.slug}.md`;
    const status = adr.status[0].toUpperCase() + adr.status.slice(1) + (adr.supersededBy ? ` by ADR ${adr.supersededBy}` : '');
    const d = doc(path, `ADR ${adr.id}: ${adr.title}`);
    d.line(`Status: ${status}`); d.blank();
    d.line('## Context'); d.blank(); d.line(adr.context); d.blank();
    d.line('## Decision'); d.blank(); d.line(adr.decision); d.blank();
    d.line('## Consequences'); d.blank(); d.line(adr.consequences);
    adrPaths.set(adr.id, d);
  }
  const behaviours = doc('docs/behaviours.md', `${title} behaviours`);
  const behaviourLines = new Map();
  for (const b of spec.behaviours) behaviourLines.set(b.id, behaviours.line(`- ${b.label} (${b.status}).`));

  // Code
  const codeDocs = new Map();
  for (const f of spec.code.files) {
    const header = { ts: '// ', cs: '// ', py: '# ', js: '// ', ps1: '# ' }[f.path.split('.').pop()] ?? '// ';
    const text = [header + 'Synthetic code for the division ontology demo.', ...f.body].join('\n') + '\n';
    put(root, f.path, text);
    if (f.id) codeDocs.set(f.id, { path: f.path, endLine: text.split('\n').length - 1 });
  }

  put(root, 'README.md', `# ${title}\n\n${spec.readme}\n\nThis repository is synthetic. It was generated for the division ontology demo and describes no real system.\n\n- Architecture: docs/architecture/\n- Decisions: docs/adr/\n- Behaviours: docs/behaviours.md\n- Source knowledge graph: graph/\n`);
  for (const d of docs.values()) put(root, d.path, d.text);

  // ------------------------------------------------------------------ graph
  const w = new Writer();
  const node = x => namedNode(base + x);
  const kit = x => namedNode(K + x);
  const add = (s, p, o) => w.addQuad(quad(node(s), namedNode(p), o));
  const lit = x => literal(String(x));
  const int = x => literal(String(x), namedNode(XSD + 'integer'));
  const blobs = new Map();
  const blob = path => { if (!blobs.has(path)) blobs.set(path, blobOf(root, path)); return blobs.get(path); };
  const evidence = new Map();
  const evidenceFor = (path, startLine, endLine, role = 'implementation') => {
    const name = `ev-${role}-${path.replace(/[^a-z0-9]+/gi, '-')}-${startLine}-${endLine}`.toLowerCase();
    if (!evidence.has(name)) {
      evidence.set(name, true);
      add(name, RDF + 'type', kit('GraphEvidence'));
      add(name, K + 'path', lit(path)); add(name, K + 'startLine', int(startLine)); add(name, K + 'endLine', int(endLine));
      add(name, K + 'blobId', lit(blob(path))); add(name, K + 'role', kit('role-' + role));
    }
    return name;
  };
  const graphNode = (name, label, kind) => {
    add(name, RDF + 'type', kit('GraphNode')); add(name, K + 'kind', kind); add(name, RDFS + 'label', lit(label));
  };
  const assertions = [];
  const assertion = (name, subject, object, relationship, basis, ev) => {
    add(name, RDF + 'type', kit('GraphAssertion'));
    w.addQuad(quad(node(name), kit('subject'), node(subject)));
    w.addQuad(quad(node(name), kit('object'), node(object)));
    add(name, K + 'relationship', namedNode(relationship)); add(name, K + 'basis', kit(basis));
    w.addQuad(quad(node(name), kit('evidence'), node(ev)));
    assertions.push(name);
    return name;
  };
  const citeEvidence = key => { const c = cite.get(key); return evidenceFor(c.doc.path, c.line, c.line); };

  const mappings = [];
  const key = name => ({ sourceId: id, nodeIri: base + name });
  const map = (name, level, role, parent, support, ev) => mappings.push({ ...key(name), level, role, ...(parent ? { parent: key(parent) } : {}), supportAssertionIri: base + support, supportEvidenceIri: base + ev });

  for (const p of spec.people) graphNode(p.id, p.label, namedNode(PERSON));
  for (const c of spec.containers.filter(c => !c.existing)) graphNode(c.id, c.label, kit('component'));
  for (const c of spec.components.filter(c => !c.existing)) graphNode(c.id, c.label, kit('component'));
  for (const e of spec.externals.filter(e => !e.existing)) graphNode(e.id, e.label, kit('system'));
  for (const f of spec.code.files.filter(f => f.id)) graphNode(f.id, f.label, kit('source-symbol'));

  // Containment. The standard graph already states containment for the existing nodes.
  for (const c of spec.containers.filter(c => !c.existing)) {
    const ev = citeEvidence('node:' + c.id);
    map(c.id, 'container', 'container', 'system', assertion(`a-system-contains-${c.id}`, 'system', c.id, K + 'contains', 'direct', ev), ev);
  }
  for (const c of spec.components.filter(c => !c.existing)) {
    const ev = citeEvidence('node:' + c.id);
    map(c.id, 'component', 'component', c.parent, assertion(`a-${c.parent}-contains-${c.id}`, c.parent, c.id, K + 'contains', 'direct', ev), ev);
  }
  for (const f of spec.code.files.filter(f => f.id)) {
    const code = codeDocs.get(f.id);
    const ev = evidenceFor(code.path, 1, code.endLine);
    const a = assertion(`a-${f.parent}-contains-${f.id}`, f.parent, f.id, K + 'contains', 'direct', ev);
    map(f.id, 'code', 'code', f.parent, a, ev);
  }
  for (const [from, to] of spec.code.calls) {
    const code = codeDocs.get(from);
    assertion(`a-${from}-calls-${to}`, from, to, K + 'communicates-with', 'direct', evidenceFor(code.path, 1, code.endLine));
  }

  // Flows between people, containers, components and external systems
  for (const { from, to, basis, doc: d, line } of flowCites) {
    assertion(`a-${from}-to-${to}`, from, to, K + 'communicates-with', basis, evidenceFor(d.path, line, line));
  }
  for (const p of spec.people) {
    const ev = citeEvidence('node:' + p.id);
    const a = assertion(`a-${p.id}-uses-system`, p.id, 'system', K + 'communicates-with', 'direct', ev);
    map(p.id, 'context', 'person', null, a, ev);
  }
  for (const e of spec.externals.filter(e => !e.existing)) {
    const ev = citeEvidence('node:' + e.id);
    const outbound = spec.flows.some(([from, to]) => from !== e.id && to === e.id);
    const a = outbound
      ? assertion(`a-system-to-${e.id}`, 'system', e.id, K + 'communicates-with', 'direct', ev)
      : assertion(`a-${e.id}-to-system`, e.id, 'system', K + 'communicates-with', 'direct', ev);
    map(e.id, 'context', 'software-system', null, a, ev);
  }

  // Design records (schema 2): decisions and behaviours cite their selected document.
  for (const adr of spec.decisions) {
    const d = adrPaths.get(adr.id);
    const name = `adr-${adr.id}`;
    graphNode(name, `ADR ${adr.id}: ${adr.title}`, kit('decision'));
    add(name, K + 'designStatus', kit(adr.status));
    w.addQuad(quad(node(name), kit('evidence'), node(evidenceFor(d.path, 1, d.lines.length, 'selected-document'))));
    assertion(`a-${name}-applies-to-${adr.appliesTo}`, name, adr.appliesTo, APPLIES_TO, 'direct', evidenceFor(d.path, 1, d.lines.length));
  }
  for (const adr of spec.decisions.filter(a => a.supersededBy)) {
    const d = adrPaths.get(adr.id);
    assertion(`a-adr-${adr.id}-superseded-by-${adr.supersededBy}`, `adr-${adr.id}`, `adr-${adr.supersededBy}`, K + 'superseded-by', 'direct', evidenceFor(d.path, 3, 3));
  }
  for (const b of spec.behaviours) {
    const name = `behaviour-${b.id}`;
    graphNode(name, b.label, kit('behaviour'));
    add(name, K + 'designStatus', kit(b.status));
    const line = behaviourLines.get(b.id);
    w.addQuad(quad(node(name), kit('evidence'), node(evidenceFor('docs/behaviours.md', line, line, 'selected-document'))));
  }

  // Coverage beyond the standard docs/** and private/** records.
  add('coverage-src', RDF + 'type', kit('GraphCoverage')); add('coverage-src', K + 'pathSelector', lit('src/**'));
  add('coverage-src', K + 'priority', int(2)); add('coverage-src', K + 'status', kit('covered'));
  add('coverage-unmapped', RDF + 'type', kit('GraphCoverage')); add('coverage-unmapped', K + 'pathSelector', lit(spec.unknownCoverage.selector));
  add('coverage-unmapped', K + 'priority', int(3)); add('coverage-unmapped', K + 'status', kit('unknown'));
  add('coverage-unmapped', K + 'reason', lit(spec.unknownCoverage.reason));

  let turtle; w.end((error, text) => { if (error) throw error; turtle = text; });
  put(root, 'graph/architecture.ttl', turtle);

  // Bindings are completed by setup once every source's base IRI is known.
  const bindings = spec.externals.filter(e => e.bind).map(e => {
    const integ = spec.integrations[e.integration];
    const d = integration(e.integration);
    const flow = flowCites.find(f => f.to === e.id && f.doc === d) ?? flowCites.find(f => f.to === e.id);
    return {
      fromSourceId: id, externalNodeIri: base + e.id, toSystem: e.bind,
      sourceAssertionIri: base + `a-${flow.from}-to-${e.id}`, sourceEvidenceIri: base + evidenceFor(flow.doc.path, flow.line, flow.line),
      identityEvidence: { sourceId: id, path: d.path, startLine: integ.lineNumbers[0], endLine: integ.lineNumbers.at(-1), blobId: blob(d.path),
        reason: `The ${spec.integrations[e.integration].title.toLowerCase()} document names the ${e.bind} system as the destination.` }
    };
  });
  return { mappings, bindings, assertions: assertions.length };
}
