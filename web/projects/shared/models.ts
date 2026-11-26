export type UserRole = 'Customer' | 'BackOffice';
export type KycStatus = 'NotSubmitted' | 'Pending' | 'Approved' | 'Rejected';
export type KycApplicationStatus = 'Pending' | 'Approved' | 'Rejected';
export type CashRequestType = 'Deposit' | 'Withdrawal';
export type CashRequestStatus = 'Pending' | 'Completed' | 'Rejected';
export type CashTransactionType = 'Deposit' | 'Withdrawal' | 'OrderBuy' | 'OrderSell';
export type OrderSide = 'Buy' | 'Sell';
/** Buy orders wait in AwaitingCash until the Cash service reserves the amount (then Pending) or declines it (Rejected). */
export type FundOrderStatus = 'AwaitingCash' | 'Pending' | 'Executed' | 'Cancelled' | 'Rejected';
export type JobRunStatus = 'Running' | 'Succeeded' | 'Failed';

export interface User {
  id: number;
  email: string;
  fullName: string;
  role: UserRole;
  tenant: string;
  customerId: number | null;
  customerNumber: string | null;
  kycStatus: KycStatus | null;
}

export interface AuthResponse {
  token: string;
  expiresAt: string;
  user: User;
}

export interface Register {
  fullName: string;
  email: string;
  phone: string | null;
  password: string;
}

export interface KycSubmission {
  nationalId: string;
  dateOfBirth: string;
  nationality: string;
  address: string;
  occupation: string;
  sourceOfFunds: string;
  annualIncome: number;
}

export interface KycApplication extends KycSubmission {
  id: number;
  customerId: number;
  customerNumber: string;
  customerName: string;
  customerEmail: string;
  status: KycApplicationStatus;
  reviewNotes: string | null;
  reviewedBy: string | null;
  submittedAt: string;
  reviewedAt: string | null;
}

export interface MyKyc {
  kycStatus: KycStatus;
  application: KycApplication | null;
}

export interface CustomerSummary {
  id: number;
  customerNumber: string;
  fullName: string;
  email: string;
  phone: string | null;
  kycStatus: KycStatus;
  createdAt: string;
  accountNumber: string | null;
  cashBalance: number | null;
  cashAvailable: number | null;
}

export interface CashAccount {
  id: number;
  accountNumber: string;
  currency: string;
  balance: number;
  reserved: number;
  available: number;
}

export interface CashTransaction {
  id: number;
  type: CashTransactionType;
  amount: number;
  balanceAfter: number;
  reference: string;
  createdAt: string;
}

export interface CashRequest {
  id: number;
  accountNumber: string;
  customerName: string | null;
  type: CashRequestType;
  amount: number;
  status: CashRequestStatus;
  bankReference: string | null;
  iban: string | null;
  notes: string | null;
  createdAt: string;
  processedAt: string | null;
}

export interface MyCash {
  account: CashAccount;
  transactions: CashTransaction[];
  requests: CashRequest[];
}

export interface Fund {
  id: number;
  code: string;
  name: string;
  category: string;
  currency: string;
  nav: number;
  navDate: string;
  minInvestment: number;
  isActive: boolean;
}

export type FundUpsert = Omit<Fund, 'id' | 'currency' | 'navDate'>;

export interface FundOrder {
  id: number;
  orderNumber: string;
  customerId: number;
  customerName: string | null;
  fundId: number;
  fundCode: string;
  fundName: string;
  side: OrderSide;
  amount: number | null;
  units: number | null;
  nav: number | null;
  status: FundOrderStatus;
  statusReason: string | null;
  createdAt: string;
  executedAt: string | null;
}

export interface PlaceOrder {
  fundId: number;
  side: OrderSide;
  amount: number | null;
  units: number | null;
}

export interface Holding {
  fundId: number;
  fundCode: string;
  fundName: string;
  units: number;
  nav: number;
  navDate: string;
  marketValue: number;
}

export interface Portfolio {
  currency: string;
  cashBalance: number;
  cashAvailable: number;
  holdingsValue: number;
  totalValue: number;
  holdings: Holding[];
  recentOrders: FundOrder[];
}

export interface JobRun {
  id: number;
  jobName: string;
  startedAt: string;
  finishedAt: string | null;
  status: JobRunStatus;
  itemsProcessed: number;
  message: string | null;
}

export interface BackOfficeDashboard {
  customers: number;
  kycPending: number;
  ordersPending: number;
  depositsPending: number;
  withdrawalsPending: number;
  cashHeld: number;
  assetsUnderManagement: number;
  recentOrders: FundOrder[];
  recentJobs: JobRun[];
}
