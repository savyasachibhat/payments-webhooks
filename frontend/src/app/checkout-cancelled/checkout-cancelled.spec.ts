import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { CheckoutCancelled } from './checkout-cancelled';

describe('CheckoutCancelled', () => {
  let component: CheckoutCancelled;
  let fixture: ComponentFixture<CheckoutCancelled>;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CheckoutCancelled],
      providers: [provideRouter([])]
    }).compileComponents();

    fixture = TestBed.createComponent(CheckoutCancelled);
    component = fixture.componentInstance;
    await fixture.whenStable();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });
});
