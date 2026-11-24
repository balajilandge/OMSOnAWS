export type OrderStatus = 'Pending' | 'Confirmed' | 'Shipped' | 'Delivered' | 'Cancelled';
export const ORDER_STATUSES: OrderStatus[] = ['Pending', 'Confirmed', 'Shipped', 'Delivered', 'Cancelled'];

export interface Customer {
  id: number;
  name: string;
  email: string;
  phone?: string | null;
  address?: string | null;
  createdAt: string;
  orderCount: number;
}
export type CustomerUpsert = Pick<Customer, 'name' | 'email' | 'phone' | 'address'>;

export interface Product {
  id: number;
  sku: string;
  name: string;
  description?: string | null;
  price: number;
  stockQuantity: number;
  isActive: boolean;
}
export type ProductUpsert = Omit<Product, 'id'>;

export interface OrderSummary {
  id: number;
  orderNumber: string;
  customerId: number;
  customerName: string;
  status: OrderStatus;
  orderDate: string;
  totalAmount: number;
  itemCount: number;
}

export interface OrderItem {
  id: number;
  productId: number;
  productSku: string;
  productName: string;
  quantity: number;
  unitPrice: number;
  lineTotal: number;
}

export interface OrderDetail extends Omit<OrderSummary, 'itemCount'> {
  updatedAt?: string | null;
  shippingAddress?: string | null;
  notes?: string | null;
  items: OrderItem[];
}

export interface CreateOrder {
  customerId: number;
  shippingAddress?: string | null;
  notes?: string | null;
  items: { productId: number; quantity: number }[];
}

export interface Dashboard {
  totalOrders: number;
  pendingOrders: number;
  totalRevenue: number;
  customers: number;
  products: number;
  lowStockProducts: number;
  ordersByStatus: Record<OrderStatus, number>;
  recentOrders: OrderSummary[];
}
